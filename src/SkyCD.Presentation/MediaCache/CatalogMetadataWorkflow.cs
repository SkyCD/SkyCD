using SkyCD.Database.CouchbaseLite;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Looks up provider metadata and persists facts for the current catalog entry snapshot.</summary>
public sealed class CatalogMetadataWorkflow
{
    public static readonly TimeSpan DefaultOnlineMetadataTimeout = TimeSpan.FromSeconds(10);

    private readonly CatalogDocumentRepository repository;
    private readonly MediaExtensionManager sources;
    private readonly TimeSpan onlineMetadataTimeout;

    public CatalogMetadataWorkflow(CatalogDocumentRepository repository, MediaExtensionManager sources, TimeSpan? onlineMetadataTimeout = null)
    {
        this.repository = repository;
        this.sources = sources;
        this.onlineMetadataTimeout = onlineMetadataTimeout ?? DefaultOnlineMetadataTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.onlineMetadataTimeout, TimeSpan.Zero);
    }

    public bool IsAvailable => sources.LookupSources(includeOptIn: true).Any();

    public bool CanRunOptInLookup => sources.CanRunOptInLookup();

    public async Task<bool> EnrichAsync(string entryId, CancellationToken cancellationToken,
        string? requestedField = null, bool includeOptIn = false, bool attachOriginalFile = false,
        IReadOnlyDictionary<string, string>? providerProperties = null, IReadOnlySet<string>? providerIds = null,
        IReadOnlyList<string>? missingFields = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAvailable || repository.Get(entryId) is not { } entry)
        {
            return false;
        }

        var originalProperties = new PropertiesCollection(entry.Properties);
        var contentType = await ResolveContentTypeAsync(entry, cancellationToken).ConfigureAwait(false);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, id => repository.Get(id));
        var run = await GatherOnlineMetadataAsync(entry, contentType, requestedField, includeOptIn,
            attachOriginalFile, providerProperties, providerIds, missingFields, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (requestedField is not null && !run.Facts.ContainsKey(requestedField))
            return false;

        return SaveOnlineMetadata(entryId, fingerprint, run.Facts, run.FileProperties,
            originalProperties, entry.Type == CatalogDocumentType.File ? contentType : null, cancellationToken);
    }

    private async Task<(IReadOnlyDictionary<string, string> Facts, PropertiesCollection FileProperties)>
        GatherOnlineMetadataAsync(CatalogDocument entry, string? contentType,
        string? requestedField, bool includeOptIn, bool attachOriginalFile,
        IReadOnlyDictionary<string, string>? providerProperties, IReadOnlySet<string>? providerIds,
        IReadOnlyList<string>? missingFields, CancellationToken cancellationToken)
    {
        var providers = sources.LookupSources(includeOptIn)
            .Where(source => (providerIds is null || providerIds.Contains(source.SourceId)) &&
                (requestedField is null || source.IsOptIn))
            .OrderBy(source => source.IsOptIn).ToArray();

        var fileProperties = providers.Length > 0 && requestedField is null && providerIds is null
            ? await CaptureOptInMetadataAsync(entry, cancellationToken).ConfigureAwait(false)
            : new PropertiesCollection();
        MediaMetadataService.ApplyCatalogProperties(entry.Properties, fileProperties);

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cachedPreviews = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var remainingBytes = 4 * 1024 * 1024;
        var populatedFields = entry.Properties.Where(pair => !string.IsNullOrWhiteSpace(pair.Value?.ToString()))
            .Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entry.Properties)
        {
            if (CatalogMetadataProperties.IsSearchableProperty(key, value) &&
                Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text)
            {
                properties[key] = text;
            }
        }

        if (includeOptIn && !attachOriginalFile && providerIds is null)
        {
            foreach (var key in new[] { KnownPropertyKeys.Thumbnail, KnownPropertyKeys.CoverImage })
            {
                if (CatalogMetadataProperties.ReadImage(entry.Properties, key) is { } preview &&
                    preview.Bytes.Length <= remainingBytes)
                {
                    cachedPreviews[key] = preview.Bytes;
                    remainingBytes -= preview.Bytes.Length;
                }
            }
        }

        if (requestedField is not null)
            properties.Remove(requestedField);
        properties["FileName"] = entry.Name;
        if (providerProperties is not null)
        {
            foreach (var (key, value) in providerProperties)
                properties[key] = value;
        }

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var query = properties.GetValueOrDefault("Title") ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        using var catalogFile = entry.Type == CatalogDocumentType.File
            ? new MetadataGatheringInput(new CatalogMetadataSource(entry.Size)) { MimeType = contentType }
            : null;
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var target = MetadataTarget.Text(providerIds is null ? query : string.Empty);
        foreach (var provider in providers)
        {
            string[] requestedKeys = requestedField is not null ? [requestedField] : (missingFields ?? [])
                .Where(key => !properties.ContainsKey(key) && !populatedFields.Contains(key)).ToArray();
            if (provider.IsOptIn && providerIds is null && requestedKeys.Length == 0)
                continue;

            var source = provider.SourceId;
            properties.Remove(KnownPropertyKeys.MimeType);
            using var original = provider.IsOptIn && attachOriginalFile
                ? OpenOriginalInput(entry, contentType)
                : null;
            if (provider.IsOptIn && attachOriginalFile && original is null)
                continue;

            var run = await sources.FetchAsync([source], target,
                language.Length == 2 && language != "iv" ? language : "en", properties,
                provider.IsOptIn ? Timeout.InfiniteTimeSpan : onlineMetadataTimeout, cancellationToken, original ?? catalogFile,
                provider.IsOptIn ? cachedPreviews : null, throwOnFailure: requestedField is not null)
                .ConfigureAwait(false);
            if (original?.Path is { } path && !MatchesOriginal(entry, new FileInfo(path)))
                continue;

            foreach (var key in facts.Keys.ToArray())
            {
                if (run.CollectedProperties.TryGetValue(key, out var value)) facts[key] = value;
                else facts.Remove(key);
            }

            properties.Clear();
            foreach (var (key, value) in run.CollectedProperties) properties[key] = value;
            foreach (var (key, value) in run.Facts)
            {
                if (requestedField is not null
                    ? key.Equals(requestedField, StringComparison.OrdinalIgnoreCase)
                    : !provider.IsOptIn || providerIds is not null || requestedKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                    facts.TryAdd(key, value);
            }
        }

        return (facts, fileProperties);
    }

    private MetadataGatheringInput? OpenOriginalInput(CatalogDocument entry, string? contentType)
    {
        if (entry.Type != CatalogDocumentType.File ||
            !entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ||
            value is not string path || !Path.IsPathFullyQualified(path))
            return null;

        var catalog = repository.GetAll().ToDictionary(document => document.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal) { entry.Id };
        for (var parentId = entry.ParentId; parentId is not null && visited.Add(parentId) &&
            catalog.TryGetValue(parentId, out var parent); parentId = parent.ParentId)
        {
            if (parent.Type == CatalogDocumentType.NetworkFolder)
                return null;
        }

        return MatchesOriginal(entry, new FileInfo(path))
            ? new MetadataGatheringInput(path) { MimeType = contentType }
            : null;
    }

    private static bool MatchesOriginal(CatalogDocument entry, FileInfo file) =>
        file.Exists && file.Length == entry.Size && MediaMetadataService.MatchesRecordedTimestamp(entry, file);

    public string? ReadField(string entryId, string key) =>
        repository.Get(entryId)?.Properties.GetValueOrDefault(key) as string;

    public void ClearField(string entryId, string key)
    {
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(entryId) is { } entry && entry.Properties.Remove(key))
            {
                repository.Save(entryId, entry);
            }
        });
    }

    public bool CanClearField(string entryId, string key) =>
        ReadField(entryId, key) is { Length: > 0 };

    private async Task<PropertiesCollection> CaptureOptInMetadataAsync(CatalogDocument entry, CancellationToken cancellationToken)
    {
        if (entry.Type != CatalogDocumentType.File ||
            !entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ||
            value is not string path || !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            return new PropertiesCollection();
        }

        var file = new FileInfo(path);
        if (!file.Exists || file.Length != entry.Size || !MediaMetadataService.MatchesRecordedTimestamp(entry, file))
            return new PropertiesCollection();

        var properties = new PropertiesCollection();
        using var input = new MetadataGatheringInput
        {
            FileName = entry.Name,
            Path = path,
            MimeType = MediaMimeType.Normalize(ReadString(entry.Properties, KnownPropertyKeys.MimeType)),
            GroupKey = MediaSourceFingerprint.GroupKeyFor(entry)
        };
        await sources.ProcessAsync(MetadataTarget.FilePath(path), input,
            token => MediaMetadataService.OpenReadAsync(path, token), properties,
            length: file.Length, cancellationToken: cancellationToken,
            limits: sources.GetWholeFileReadLimits(file.Length),
            selection: MediaProviderSelection.OptInMetadata).ConfigureAwait(false);
        return CatalogMetadataProperties.Create(properties
            .Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!));
    }

    private async Task<string?> ResolveContentTypeAsync(CatalogDocument entry, CancellationToken cancellationToken)
    {
        var stored = MediaMimeType.Normalize(ReadString(entry.Properties, KnownPropertyKeys.MimeType));
        var path = ReadString(entry.Properties, KnownPropertyKeys.FullName);
        var properties = new PropertiesCollection();
        using var input = new MetadataGatheringInput
        {
            FileName = entry.Name,
            Path = path,
            MimeType = stored
        };
        var target = !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? MetadataTarget.FilePath(path)
            : MetadataTarget.Text(entry.Name);
        await sources.ProcessBuiltInsAsync(target, input, properties, entry.Size, cancellationToken)
            .ConfigureAwait(false);
        return MediaMimeType.Normalize(ReadString(properties, KnownPropertyKeys.MimeType)) ?? stored;
    }

    private static string? ReadString(PropertiesCollection properties, string key) =>
        properties.TryGetValue(key, out var value) && value is not null ? value.ToString() : null;

    private sealed class CatalogMetadataSource(long length) : MemoryStream([], writable: false)
    {
        public override long Length => length;
    }

    internal bool SaveOnlineMetadata(string entryId, string sourceFingerprint, IReadOnlyDictionary<string, string> facts,
        PropertiesCollection? fileProperties = null, PropertiesCollection? originalProperties = null,
        string? resolvedMimeType = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFingerprint);

        var updates = new PropertiesCollection();
        if (resolvedMimeType is not null)
            updates[KnownPropertyKeys.MimeType] = resolvedMimeType;
        if (fileProperties is not null)
            MediaMetadataService.ApplyCatalogProperties(updates, fileProperties);
        var onlineProperties = CatalogMetadataProperties.Create(facts
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(pair => pair.Key, pair => (object)pair.Value, StringComparer.OrdinalIgnoreCase));
        MediaMetadataService.ApplyCatalogProperties(updates, onlineProperties);

        var matched = false;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (repository.Get(entryId) is not { } entry ||
                MediaSourceFingerprint.ForCatalogEntry(entry, id => repository.Get(id)) != sourceFingerprint)
            {
                return;
            }

            var changed = false;
            foreach (var (key, value) in updates)
            {
                var current = entry.Properties.GetValueOrDefault(key);
                if (SameValue(current, value) ||
                    originalProperties is not null && !SameValue(current, originalProperties.GetValueOrDefault(key)))
                {
                    continue;
                }

                entry.Properties[key] = value;
                changed = true;
            }

            if (changed)
                repository.Save(entryId, entry);
            cancellationToken.ThrowIfCancellationRequested();
            matched = true;
        });
        return matched;
    }

    private static bool SameValue(object? left, object? right) =>
        left is byte[] first && right is byte[] second ? first.AsSpan().SequenceEqual(second) : Equals(left, right);
}

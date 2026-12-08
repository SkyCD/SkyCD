using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.MediaCache;

public sealed class MissingDataEditor(CatalogDocumentRepository repository, IMediaCacheStore store,
    RequiredFieldRules? fieldRules = null)
{
    private readonly RequiredFieldRules requiredFields = fieldRules ?? new();

    public MissingDataEditor WithRules(RequiredFieldRules rules) => new(repository, store, rules);

    public IReadOnlyList<string> GetMissingFields(string entryId)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return [];
        }

        var records = store.GetRecordsForEntry(entryId);
        var populated = records
            .Where(record => record.State is MediaCacheRecordState.Captured or MediaCacheRecordState.Stale
                or MediaCacheRecordState.Missing)
            .SelectMany(record => record.Metadata)
            .Where(value => HasValue(value.GetPayload()))
            .Select(value => value.Key)
            .Concat(entry.Properties.Where(pair => HasValue(pair.Value)).Select(pair => pair.Key))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (populated.Contains(CatalogDescriptionService.DescriptionFieldKey))
        {
            populated.Add("Description");
        }

        var type = requiredFields.ResolveFileType(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, type);
        return requiredFields.ForMimeType(type).Where(field => !populated.Contains(field)).ToArray();
    }

    public void Save(string entryId, IReadOnlyDictionary<string, string?> values)
    {
        var edits = GetMissingFields(entryId)
            .Where(key => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (edits.Length == 0 || repository.Get(entryId) is not { } entry)
        {
            return;
        }

        var updated = entry.WithName(entry.Name);
        foreach (var key in edits)
        {
            updated.Properties[key] = values[key]!.Trim();
        }
        repository.Save(updated.Id, updated);
    }

    public async Task<IReadOnlyList<VideoProviderMatch>> SuggestVideoMatchesAsync(string entryId,
        OnlineMetadataExtensionManager sources, CancellationToken cancellationToken)
    {
        if (repository.Get(entryId) is not { } entry || !IsVideo(entry))
            return [];

        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in store.GetRecordsForEntry(entryId)
                     .Where(record => record.State == MediaCacheRecordState.Captured && record.Fingerprint == fingerprint)
                     .OrderByDescending(record => record.Priority))
        {
            foreach (var field in record.Metadata)
            {
                if (Convert.ToString(field.GetPayload(), CultureInfo.InvariantCulture) is { } value && HasValue(value))
                    properties.TryAdd(field.Key, value);
            }
        }

        foreach (var (key, payload) in entry.Properties)
        {
            if (Convert.ToString(payload, CultureInfo.InvariantCulture) is { } value && HasValue(value))
                properties[key] = value;
        }

        var explicitClassification = properties.GetValueOrDefault("IsAnime");
        var isAnime = bool.TryParse(explicitClassification, out var classified) ? classified
            : HasAnimeLabel(properties.GetValueOrDefault("Type")) || HasAnimeLabel(properties.GetValueOrDefault("Genre"));
        var request = new OnlineMetadataSuggestionRequest(entry.Name, properties);
        var missing = sources.SuggestionProviders.Where(provider => ReadCatalogValue(entry, provider.ProviderIdProperty) is null);
        return await Task.WhenAll(missing.Select(async provider =>
        {
            var candidates = !provider.RequiresAnimeClassification || isAnime
                ? await sources.SuggestAsync(provider, request, cancellationToken).ConfigureAwait(false)
                : [];
            return new VideoProviderMatch(provider, candidates);
        })).ConfigureAwait(false);
    }

    public bool IsProviderIdMissing(string entryId, IOnlineMetadataSuggestionCapability provider) =>
        repository.Get(entryId) is { } entry && ReadCatalogValue(entry, provider.ProviderIdProperty) is null;

    public IReadOnlyList<IOnlineMetadataSuggestionCapability> SaveProviderIds(string entryId,
        IReadOnlyList<IOnlineMetadataSuggestionCapability> providers, IReadOnlyDictionary<string, string?> values)
    {
        if (repository.Get(entryId) is not { } entry || !IsVideo(entry)) return [];

        var edits = providers.Where(provider => ReadCatalogValue(entry, provider.ProviderIdProperty) is null &&
            values.TryGetValue(provider.ProviderIdProperty, out var value) && HasValue(value)).ToArray();
        if (edits.Length == 0) return [];

        var updated = entry.WithName(entry.Name);
        foreach (var provider in edits)
            updated.Properties[provider.ProviderIdProperty] = values[provider.ProviderIdProperty]!.Trim();
        repository.Save(updated.Id, updated);
        return edits;
    }

    public async Task FetchProviderMetadataAsync(string entryId, OnlineMetadataExtensionManager sources,
        IReadOnlyList<IOnlineMetadataSuggestionCapability> providers, CancellationToken cancellationToken)
    {
        if (repository.Get(entryId) is not { } entry || !IsVideo(entry)) return;

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ContentType"] = requiredFields.ResolveFileType(entry)!,
            ["FileName"] = entry.Name
        };
        var sourceIds = new List<string>();
        foreach (var provider in providers)
        {
            if (ReadCatalogValue(entry, provider.ProviderIdProperty) is not { } id) continue;
            properties[provider.ProviderIdProperty] = id;
            sourceIds.Add(provider.SourceId);
        }

        if (sourceIds.Count == 0) return;
        var request = new OnlineMetadataRequest(null, null, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
        {
            Properties = properties
        };
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        var run = await sources.FetchConfirmedAsync(sourceIds, request, cancellationToken).ConfigureAwait(false);
        new CatalogDescriptionService(repository, store).SaveOnlineMetadata(entryId, fingerprint, run,
            DateTimeOffset.UtcNow, preserveMissingFacts: true);
    }

    private bool IsVideo(CatalogDocument entry) =>
        requiredFields.ResolveFileType(entry)?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ReadCatalogValue(CatalogDocument entry, string key) =>
        entry.Properties.TryGetValue(key, out var value) && HasValue(value) ? value!.ToString()?.Trim() : null;

    private static bool HasAnimeLabel(string? value) =>
        value?.Split([',', ';', '|'], StringSplitOptions.TrimEntries)
            .Contains("Anime", StringComparer.OrdinalIgnoreCase) == true;

    private static bool HasValue(object? value) =>
        value is not null && (value is not string text || !string.IsNullOrWhiteSpace(text));
}

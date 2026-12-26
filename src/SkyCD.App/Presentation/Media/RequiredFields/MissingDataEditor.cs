using SkyCD.Core.Catalog.Persistence;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Scanning.Metadata.Suggestions;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.MediaCache;

public sealed class MissingDataEditor(CatalogDocumentRepository repository,
    RequiredFieldRules? fieldRules = null)
{
    private readonly RequiredFieldRules requiredFields = fieldRules ?? new();

    public MissingDataEditor WithRules(RequiredFieldRules rules) => new(repository, rules);

    public IReadOnlyList<string> GetMissingFields(string entryId)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return [];
        }

        var populated = entry.Properties.Where(pair => HasValue(pair.Value)).Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var type = requiredFields.ResolveFileType(entry);
        SaveResolvedType(repository, entry, type);
        return requiredFields.ForMimeType(type).Where(field => !populated.Contains(field)).ToArray();
    }

    private static void SaveResolvedType(CatalogDocumentRepository repository, CatalogDocument entry, string? mimeType)
    {
        if (mimeType is null || entry.Type != CatalogDocumentType.File ||
            Equals(entry.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType), mimeType))
            return;

        DatabaseGate.Run(repository.Collection.Database, () =>
        {
            var current = repository.Get(entry.Id);
            if (current is null || current.Type != CatalogDocumentType.File || current.Name != entry.Name ||
                !Equals(current.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType),
                    entry.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType)) ||
                Equals(current.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType), mimeType))
                return;

            current.Properties[KnownPropertyKeys.MimeType] = mimeType;
            repository.Save(current.Id, current);
        });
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

    public async Task<IReadOnlyList<MetadataProviderMatch>> SuggestMetadataAsync(string entryId,
        MetadataSuggestionsService suggestions, CancellationToken cancellationToken)
    {
        if (repository.Get(entryId) is not { } entry)
            return [];

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, payload) in entry.Properties)
        {
            if (Convert.ToString(payload, CultureInfo.InvariantCulture) is { } value && HasValue(value))
                properties[key] = value;
        }

        var matches = await suggestions.SuggestAsync(entry.Name, requiredFields.ResolveFileType(entry), properties,
            cancellationToken, provider => ReadCatalogValue(entry, provider.ProviderIdProperty) is null).ConfigureAwait(false);
        return matches.Select(match => new MetadataProviderMatch(match.Provider, match.Candidates)).ToArray();
    }

    public bool IsProviderIdMissing(string entryId, IMetadataSuggestionsCapability provider) =>
        repository.Get(entryId) is { } entry && ReadCatalogValue(entry, provider.ProviderIdProperty) is null;

    public IReadOnlyList<IMetadataSuggestionsCapability> SaveProviderIds(string entryId,
        IReadOnlyList<IMetadataSuggestionsCapability> providers, IReadOnlyDictionary<string, string?> values)
    {
        if (repository.Get(entryId) is not { } entry) return [];

        var edits = providers.Where(provider => ReadCatalogValue(entry, provider.ProviderIdProperty) is null &&
            values.TryGetValue(provider.ProviderIdProperty, out var value) && HasValue(value)).ToArray();
        if (edits.Length == 0) return [];

        var updated = entry.WithName(entry.Name);
        foreach (var provider in edits)
            updated.Properties[provider.ProviderIdProperty] = values[provider.ProviderIdProperty]!.Trim();
        repository.Save(updated.Id, updated);
        return edits;
    }

    public async Task FetchProviderMetadataAsync(string entryId, MediaExtensionManager sources,
        IReadOnlyList<IMetadataSuggestionsCapability> providers, CancellationToken cancellationToken)
    {
        if (repository.Get(entryId) is not { } entry) return;

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["FileName"] = entry.Name
        };
        if (requiredFields.ResolveFileType(entry) is { } mimeType)
            properties[KnownPropertyKeys.MimeType] = mimeType;

        var sourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in providers)
        {
            if (ReadCatalogValue(entry, provider.ProviderIdProperty) is not { } id) continue;
            properties[provider.ProviderIdProperty] = id;
            sourceIds.Add(provider.SourceId);
        }

        if (sourceIds.Count == 0) return;
        await new CatalogMetadataWorkflow(repository, sources, TimeSpan.FromSeconds(15))
            .EnrichAsync(entryId, cancellationToken, includeOptIn: true,
                providerProperties: properties,
                providerIds: sourceIds).ConfigureAwait(false);
    }

    private static string? ReadCatalogValue(CatalogDocument entry, string key) =>
        entry.Properties.TryGetValue(key, out var value) && HasValue(value) ? value!.ToString()?.Trim() : null;

    private static bool HasValue(object? value) =>
        value is not null && (value is not string text || !string.IsNullOrWhiteSpace(text));
}

using System.Collections.Concurrent;
using System.Text.Json;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Plugin.Sample.CatalogFixture;

/// <summary>Fixture plugin that round-trips format metadata sections across catalog conversion.</summary>
public sealed class CatalogMetadataFixture : ICatalogImportPluginCapability, ICatalogMetadataProvider
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, object?>> MetadataByCatalog =
        new(StringComparer.Ordinal);

    public Task<ImportOutcome?> OnEntriesImportedAsync(
        IReadOnlyList<CatalogRecord> entries,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ImportOutcome?>(null);

    public Task<ImportOutcome?> OnCatalogImportedAsync(
        IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, JsonElement> metadata,
        string catalogId,
        CancellationToken cancellationToken = default)
    {
        var preserved = metadata.ToDictionary(
            static pair => pair.Key,
            static pair => (object?)pair.Value.Clone(),
            StringComparer.Ordinal);
        if (preserved.Count == 0)
        {
            MetadataByCatalog.TryRemove(catalogId, out _);
        }
        else
        {
            MetadataByCatalog[catalogId] = preserved;
        }

        return Task.FromResult<ImportOutcome?>(null);
    }

    public IReadOnlyDictionary<string, object?> GetCatalogMetadata(string catalogId) =>
        MetadataByCatalog.TryGetValue(catalogId, out var metadata)
            ? metadata
            : new Dictionary<string, object?>(StringComparer.Ordinal);
}

using SkyCD.SDK.Services;
using System.Text.Json;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.Sample.CatalogFixture;

public sealed class JsonWriterFixture : IFileExporter
{
    public FileFormatDescriptor SupportedFormat { get; } =
        new("skycd-json", "Fixture JSON export", [".json"], ["application/json"], false, true);

    public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
        ICatalogReadRepository catalog, CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        var collisions = new List<string>();
        await foreach (var record in records.WithCancellation(cancellationToken))
        {
            var group = record.Properties.Keys.GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(names => names.Skip(1).Any());
            if (group is not null)
            {
                collisions.Add($"{record.Name} ({string.Join(" / ", group)})");
            }
        }

        List<FileFormatDataLossItem> result =
        [
            new("tags", "tagDefinitions", 0),
            new("locations", "locationDefinitions", 0)
        ];
        if (collisions.Count > 0)
        {
            result.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                "propertyNameOlderReaderCompatibility", collisions.Count, string.Join(", ", collisions.Take(3))));
        }

        return result;
    }

    public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
        IReadOnlyDictionary<string, object?>? metadata = null, CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        var rows = new List<Dictionary<string, object?>>();
        await foreach (var record in records.WithCancellation(cancellationToken))
        {
            var properties = new Dictionary<string, object?>(record.Properties, StringComparer.Ordinal);
            if (record.SourceType is not null)
            {
                properties["skycd.live_source_type"] = record.SourceType;
            }

            var kind = record.Kind.ToString();
            var row = new Dictionary<string, object?>
            {
                ["id"] = record.Id,
                ["nodeId"] = record.Id,
                ["parentId"] = record.ParentId,
                ["name"] = record.Name,
                ["type"] = kind,
                ["kind"] = kind.ToLowerInvariant(),
                ["size"] = record.Size,
                ["sizeBytes"] = record.Size,
                ["childrenCount"] = record.ChildrenCount,
                ["contentsState"] = record.ContentsState.ToString(),
                ["status"] = record.Status,
                ["properties"] = properties
            };
            var path = record.Path ?? properties.GetValueOrDefault("Path")?.ToString();
            if (!string.IsNullOrEmpty(path))
            {
                row["path"] = path;
            }

            if (properties.TryGetValue(KnownPropertyKeys.LastWriteTime, out var modified))
            {
                row["modified"] = modified;
            }

            rows.Add(row);
        }

        object payload = rows;
        if (metadata is { Count: > 0 })
        {
            payload = new Dictionary<string, object?>(metadata, StringComparer.Ordinal) { ["nodes"] = rows };
        }

        await using var stream = new FileStream(destinationPath, FileMode.CreateNew);
        await JsonSerializer.SerializeAsync(stream, new { schemaVersion = "skycd.catalog.v1", payload },
            JsonSerializerOptions.Web, cancellationToken);
        await stream.FlushAsync(cancellationToken);
        return stream.Length;
    }
}

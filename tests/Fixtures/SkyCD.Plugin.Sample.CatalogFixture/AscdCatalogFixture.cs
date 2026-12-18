using SkyCD.SDK.Services;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.Sample.CatalogFixture;

/// <summary>A structured-record fixture for host tests. Historical syntax belongs in codec conformance tests.</summary>
public sealed class AscdCatalogFixture : IFileReader, IFileWriter
{
    public const string Header = "# skycd-test catalog records";

    private const string MetadataPrefix = "# skycd.metadata ";
    private const string SourceTypeKey = "skycd.live_source_type";

    public FileFormatDescriptor SupportedFormat { get; } =
        new("legacy-ascd", "Fixture ASCD catalog", [".ascd"], [], true, true) { Priority = 1 };

    public FileReadResult ReadAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        return new FileReadResult(ReadRecordsAsync(sourcePath, metadata, cancellationToken), metadata);
    }

    private static async IAsyncEnumerable<CatalogRecord> ReadRecordsAsync(string path,
        Dictionary<string, object?> metadata, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        await using var compressed = new DeflateStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed);
        var number = 0;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') && !line.StartsWith(MetadataPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            JsonElement value;
            try
            {
                using var document = JsonDocument.Parse(line.StartsWith(MetadataPrefix, StringComparison.Ordinal)
                    ? line[MetadataPrefix.Length..]
                    : line);
                value = document.RootElement.Clone();
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"Line {number}: Invalid JSON record.", exception);
            }

            if (line.StartsWith(MetadataPrefix, StringComparison.Ordinal))
            {
                foreach (var item in value.EnumerateObject())
                {
                    metadata.Add(item.Name, item.Value);
                }

                continue;
            }

            yield return ReadRecord(value);
        }
    }

    private static CatalogRecord ReadRecord(JsonElement row)
    {
        var fields = row.EnumerateObject().ToDictionary(property => property.Name, property => property.Value,
            StringComparer.OrdinalIgnoreCase);
        string? Text(string key) => fields.GetValueOrDefault(key) is { ValueKind: JsonValueKind.String } value
            ? value.GetString() : null;
        long Number(string key) => long.TryParse(fields.GetValueOrDefault(key).ToString(),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (fields.GetValueOrDefault("properties") is { ValueKind: JsonValueKind.Object } bag)
        {
            foreach (var property in bag.EnumerateObject())
            {
                properties.Add(property.Name, property switch
                {
                    { Name: KnownPropertyKeys.ItemLocation, Value.ValueKind: JsonValueKind.Object } =>
                        property.Value.Deserialize<ItemLocation>(JsonSerializerOptions.Web),
                    { Value.ValueKind: JsonValueKind.String } => property.Value.GetString(),
                    _ => property.Value
                });
            }
        }

        Enum.TryParse<CatalogRecordKind>(Text("kind") ?? Text("type"), ignoreCase: true, out var kind);
        Enum.TryParse<CatalogRecordContentsState>(Text("contentsState"), ignoreCase: true, out var contentsState);
        return new CatalogRecord(Text("id") ?? Text("nodeId") ?? string.Empty, Text("name") ?? string.Empty, kind)
        {
            ParentId = Text("parentId") is { } parent && parent != "-1" ? parent : null,
            Path = Text("fullPath") ?? Text("path"),
            Size = fields.ContainsKey("size") ? Number("size") : Number("sizeBytes"),
            ChildrenCount = Number("childrenCount"),
            ContentsState = contentsState,
            Status = Text("status"),
            SourceType = Text("sourceType") ?? properties.GetValueOrDefault(SourceTypeKey) as string,
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(properties)
        };
    }

    public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
        ICatalogReadRepository catalog, CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        var collisions = new List<string>();
        var alternateComparer = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        await foreach (var record in records.WithCancellation(cancellationToken))
        {
            var names = record.Properties.Keys;
            var collision = names.GroupBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Skip(1).Any())
                ?? names.GroupBy(name => name, alternateComparer).FirstOrDefault(group => group.Skip(1).Any());
            if (collision is not null)
            {
                collisions.Add($"{record.Name} ({string.Join(" / ", collision)})");
            }
        }

        List<FileFormatDataLossItem> results =
        [
            new("tags", "tagDefinitions", 0),
            new("locations", "locationDefinitions", 0),
            new(FileFormatDataLossCategories.Statuses, "statusDefinitions", 0)
        ];
        if (collisions.Count != 0)
        {
            results.Add(new(FileFormatDataLossCategories.Entries, "propertyNameOlderReaderCompatibility",
                collisions.Count, string.Join(", ", collisions.Take(3))));
        }

        return results;
    }

    public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
        IReadOnlyDictionary<string, object?>? metadata = null, CancellationToken cancellationToken = default)
    {
        var records = catalog.ReadDocumentsAsync(cancellationToken);
        await using var file = new FileStream(destinationPath, FileMode.CreateNew);
        await using (var compressed = new DeflateStream(file, CompressionMode.Compress, leaveOpen: true))
        await using (var writer = new StreamWriter(compressed))
        {
            await writer.WriteLineAsync(Header.AsMemory(), cancellationToken);
            if (metadata is { Count: > 0 })
            {
                var section = MetadataPrefix + JsonSerializer.Serialize(metadata, JsonSerializerOptions.Web);
                await writer.WriteLineAsync(section.AsMemory(), cancellationToken);
            }

            await foreach (var record in records.WithCancellation(cancellationToken))
            {
                var row = JsonSerializer.Serialize(new
                {
                    record.Id,
                    record.Name,
                    record.ParentId,
                    fullPath = record.Path,
                    kind = record.Kind.ToString(),
                    record.Size,
                    record.ChildrenCount,
                    contentsState = record.ContentsState.ToString(),
                    status = record.Status ?? record.UnresolvedStatusName,
                    record.SourceType,
                    record.Properties
                }, JsonSerializerOptions.Web);
                await writer.WriteLineAsync(row.AsMemory(), cancellationToken);
            }
        }

        return file.Length;
    }
}

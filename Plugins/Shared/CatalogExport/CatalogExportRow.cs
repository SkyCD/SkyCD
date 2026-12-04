using System.Collections.Generic;

namespace SkyCD.Plugin.CatalogExport;

/// <summary>
/// One catalog node prepared for a table-oriented export. Every value is normalized to
/// text so TOML and YAML render identical field values; missing fields stay null so a
/// format can omit them on write.
/// </summary>
internal sealed record CatalogExportRow(
    string? NodeId,
    string? ParentId,
    string? Kind,
    string? Name,
    string? SizeBytes,
    string? ContentsState)
{
    internal static CatalogExportRow FromRow(IReadOnlyDictionary<string, object?> row) =>
        new(
            ReadField(row, CatalogExportSchema.NodeIdField),
            ReadField(row, CatalogExportSchema.ParentIdField),
            ReadField(row, CatalogExportSchema.KindField),
            ReadField(row, CatalogExportSchema.NameField),
            ReadField(row, CatalogExportSchema.SizeBytesField),
            ReadField(row, CatalogExportSchema.ContentsStateField));

    internal IEnumerable<KeyValuePair<string, string?>> Fields()
    {
        yield return new(CatalogExportSchema.NodeIdField, NodeId);
        yield return new(CatalogExportSchema.ParentIdField, ParentId);
        yield return new(CatalogExportSchema.KindField, Kind);
        yield return new(CatalogExportSchema.NameField, Name);
        yield return new(CatalogExportSchema.SizeBytesField, SizeBytes);
        yield return new(CatalogExportSchema.ContentsStateField, ContentsState);
    }

    private static string? ReadField(IReadOnlyDictionary<string, object?> row, string name) =>
        row.TryGetValue(name, out var value) ? value?.ToString() : null;
}

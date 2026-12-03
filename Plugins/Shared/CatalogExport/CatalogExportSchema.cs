namespace SkyCD.Plugin.CatalogExport;

/// <summary>
/// Schema names shared by the catalog-table exporters (TOML and YAML) that emit the
/// <c>skycd.catalog.v1</c> node rows.
/// </summary>
internal static class CatalogExportSchema
{
    internal const string Version = "skycd.catalog.v1";

    internal const string NodeIdField = "nodeId";
    internal const string ParentIdField = "parentId";
    internal const string KindField = "kind";
    internal const string NameField = "name";
    internal const string SizeBytesField = "sizeBytes";
    internal const string ContentsStateField = "contentsState";
}

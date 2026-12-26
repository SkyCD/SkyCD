using SkyCD.Documents;

namespace SkyCD.Core.Catalog.Writing;

internal static class CatalogStatusMetadata
{
    internal const string ItemStatusNamePropertyKey = "StatusName";
    private const string ItemStatusIconGlyphPropertyKey = "StatusIconGlyph";
    private const string ItemStatusIconColorPropertyKey = "StatusIconColor";
    private const string ItemStatusIconTextPropertyKey = "StatusIconText";

    internal static void Apply(CatalogDocument target, StatusVariantDocument? status)
    {
        target.Status = status?.Name;
        if (status is null)
        {
            target.Properties.Remove(ItemStatusNamePropertyKey);
            target.Properties.Remove(ItemStatusIconGlyphPropertyKey);
            target.Properties.Remove(ItemStatusIconColorPropertyKey);
            target.Properties.Remove(ItemStatusIconTextPropertyKey);
            return;
        }

        target.Properties[ItemStatusNamePropertyKey] = status.Name;
        target.Properties[ItemStatusIconGlyphPropertyKey] = status.IconGlyph;
        target.Properties[ItemStatusIconColorPropertyKey] =
            string.IsNullOrWhiteSpace(status.IconColor) ? "#FFFFFF" : status.IconColor;
        target.Properties[ItemStatusIconTextPropertyKey] = status.IconGlyph;
    }
}

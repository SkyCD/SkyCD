using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using IconifyBundle;

namespace SkyCD.Documents.Enum;

public static class CatalogDocumentTypeExtensions
{
    private static readonly IReadOnlyDictionary<string, CatalogDocumentType> TypesByIconGlyph =
        System.Enum.GetValues<CatalogDocumentType>().ToDictionary(ResolveIconGlyph, StringComparer.OrdinalIgnoreCase);

    public static Icon? ResolveIconArtwork(string glyph) =>
        TypesByIconGlyph.TryGetValue(glyph, out var type) ? type.ResolveIconArtwork() : null;

    private static Icon ResolveIconArtwork(this CatalogDocumentType type) => type switch
    {
        CatalogDocumentType.Media => Twemoji.FilmProjector,
        CatalogDocumentType.Folder => Twemoji.FileFolder,
        CatalogDocumentType.NetworkFolder => Twemoji.CardFileBox,
        CatalogDocumentType.NetworkResource => Twemoji.GlobeWithMeridians,
        _ => Twemoji.PageFacingUp
    };

    public static string ResolveIconGlyph(this CatalogDocumentType type)
    {
        var field = typeof(CatalogDocumentType).GetField(type.ToString(), BindingFlags.Public | BindingFlags.Static);
        var glyphAttribute = field?.GetCustomAttribute<CatalogDocumentTypeIconGlyphAttribute>();
        return glyphAttribute?.Glyph ?? "file";
    }

    public static string ToDisplayName(this CatalogDocumentType type)
    {
        var field = typeof(CatalogDocumentType).GetField(type.ToString(), BindingFlags.Public | BindingFlags.Static);
        var displayNameAttribute = field?.GetCustomAttribute<DisplayNameAttribute>();
        return displayNameAttribute?.Value ?? "Unknown";
    }
}
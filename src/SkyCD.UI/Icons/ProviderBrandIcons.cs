using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using SkyCD.Imaging;
using SkyCD.Resource.Icons.Lobe;

namespace SkyCD.UI.Icons;

/// <summary>
/// Renders the service-provider brand artwork bundled by <see cref="LobeIcons"/> (issue #2420) as flat
/// solid-filled geometry. Most assets carry their own brand colors, so one drawing reads on both the
/// light and dark themes; a brand whose mark is too dark for dark surfaces maps to its monochrome
/// variant, tinted with <see cref="DarkMonochromeFill"/>. A missing or unreadable asset returns
/// <see langword="null"/> so callers keep their neutral glyph fallback instead of showing a broken icon.
/// </summary>
public static class ProviderBrandIcons
{
    // Lobe monochrome marks use currentColor, so dark surfaces get a near-white brand mark.
    private static readonly Color DarkMonochromeFill = Color.Parse("#F4F4F4");

    private sealed record BrandArtwork(string ColorResource, string? MonochromeResource);

    private static readonly IReadOnlyDictionary<string, BrandArtwork> BrandResources =
        new Dictionary<string, BrandArtwork>(StringComparer.OrdinalIgnoreCase)
        {
            ["google"] = new("svg/google-color.svg", null),
            ["googlecloud"] = new("svg/googlecloud-color.svg", null),
            ["deepl"] = new("svg/deepl-color.svg", "svg/deepl.svg"),
            ["microsoft"] = new("svg/microsoft-color.svg", null)
        };

    private static readonly IReadOnlyDictionary<string, (Lazy<DrawingImage?> Color, Lazy<DrawingImage?>? Dark)> Artwork =
        BrandResources.ToDictionary(
            pair => pair.Key,
            pair => (
                new Lazy<DrawingImage?>(() => ReadArtwork(pair.Value.ColorResource, null)),
                pair.Value.MonochromeResource is { } monochromeResource
                    ? new Lazy<DrawingImage?>(() => ReadArtwork(monochromeResource, DarkMonochromeFill))
                    : null),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>The brand identifiers this resolver maps to Lobe artwork, such as <c>deepl</c>.</summary>
    public static IReadOnlyCollection<string> KnownBrands => BrandResources.Keys.ToArray();

    /// <summary>Whether the brand has mapped artwork, irrespective of whether the asset loads.</summary>
    public static bool IsKnown(string? brand) =>
        !string.IsNullOrWhiteSpace(brand) && BrandResources.ContainsKey(brand.Trim());

    /// <summary>
    /// Returns the brand-colored drawing for a brand identifier, or <see langword="null"/> when the
    /// brand is unknown or its asset cannot be rendered.
    /// </summary>
    public static DrawingImage? TryCreate(string? brand) => TryCreate(brand, darkTheme: false);

    /// <summary>
    /// Returns the drawing that reads on the requested theme. Brands marked as monochrome-on-dark
    /// fall back to their color artwork when the monochrome asset cannot be rendered.
    /// </summary>
    public static DrawingImage? TryCreate(string? brand, bool darkTheme)
    {
        if (string.IsNullOrWhiteSpace(brand) || !Artwork.TryGetValue(brand.Trim(), out var artwork))
        {
            return null;
        }

        if (darkTheme && artwork.Dark?.Value is { } darkArtwork)
        {
            return darkArtwork;
        }

        return artwork.Color.Value;
    }

    private static DrawingImage? ReadArtwork(string resourceKey, Color? currentColor)
    {
        using var stream = LobeIcons.Open(resourceKey);
        return stream is null ? null : ArtworkRenderer.TryLoadFlatSvg(stream, currentColor);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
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
    // Avalonia picks the fill rule with the leading "F": F1 is non-zero winding, F0 is even-odd.
    private const string NonZeroFillRule = "F1 ";
    private const string EvenOddFillRule = "F0 ";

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
        return stream is null ? null : CreateDrawing(stream, currentColor);
    }

    private static DrawingImage? CreateDrawing(System.IO.Stream stream, Color? currentColor)
    {
        try
        {
            var svg = XDocument.Load(stream).Root;
            if (svg is null || !TryReadViewBox(svg, out var width, out var height))
            {
                return null;
            }

            var drawing = new DrawingGroup();

            // The transparent canvas fixes the drawing bounds so the artwork keeps its relative size
            // inside the icon slot instead of being scaled up to fill it.
            drawing.Children.Add(new GeometryDrawing
            {
                Brush = Brushes.Transparent,
                Geometry = new RectangleGeometry(new Rect(0, 0, width, height))
            });

            foreach (var element in svg.Elements())
            {
                // Lobe monochrome marks declare fill/fill-rule once on the root svg and let the paths inherit.
                if (!TryAddLayer(drawing, element, currentColor, svg.Attribute("fill")?.Value,
                        svg.Attribute("fill-rule")?.Value))
                {
                    return null;
                }
            }

            return drawing.Children.Count > 1 ? new DrawingImage { Drawing = drawing } : null;
        }
        catch (Exception exception) when (exception is XmlException or FormatException or ArgumentException
            or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    private static bool TryAddLayer(DrawingGroup drawing, XElement element, Color? currentColor,
        string? inheritedFill, string? inheritedFillRule)
    {
        var name = element.Name.LocalName;
        if (name is "title" or "desc" or "defs")
        {
            return true;
        }

        var fill = element.Attribute("fill")?.Value ?? inheritedFill;
        var brush = fill switch
        {
            "currentColor" when currentColor is { } tint => new SolidColorBrush(tint),
            { Length: > 1 } hex when hex[0] == '#' => new SolidColorBrush(Color.Parse(hex)),
            _ => null
        };
        if (brush is null)
        {
            return false;
        }

        var pathData = name switch
        {
            "path" => element.Attribute("d")?.Value,
            "circle" => EllipsePathData(element, "r", "r"),
            "ellipse" => EllipsePathData(element, "rx", "ry"),
            _ => null
        };
        if (string.IsNullOrWhiteSpace(pathData))
        {
            return false;
        }

        var fillRule = string.Equals(element.Attribute("fill-rule")?.Value ?? inheritedFillRule, "evenodd",
            StringComparison.OrdinalIgnoreCase)
            ? EvenOddFillRule
            : NonZeroFillRule;

        drawing.Children.Add(new GeometryDrawing
        {
            Brush = brush,
            Geometry = StreamGeometry.Parse(fillRule + pathData)
        });
        return true;
    }

    private static bool TryReadViewBox(XElement svg, out double width, out double height)
    {
        width = 0;
        height = 0;
        var parts = svg.Attribute("viewBox")?.Value.Split(
            [' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts is not { Length: 4 } ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out width) ||
            !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out height) ||
            width <= 0 || height <= 0)
        {
            return false;
        }

        return true;
    }

    private static string? EllipsePathData(XElement element, string horizontalName, string verticalName)
    {
        if (!TryReadNumber(element, "cx", out var cx) ||
            !TryReadNumber(element, "cy", out var cy) ||
            !TryReadNumber(element, horizontalName, out var horizontalRadius) ||
            !TryReadNumber(element, verticalName, out var verticalRadius))
        {
            return null;
        }

        // Two half arcs, so the closed figure is a whole ellipse expressed as path data like every layer.
        return FormattableString.Invariant(
            $"M {cx - horizontalRadius} {cy} a {horizontalRadius} {verticalRadius} 0 1 0 {horizontalRadius * 2} 0 a {horizontalRadius} {verticalRadius} 0 1 0 {horizontalRadius * -2} 0 Z");
    }

    private static bool TryReadNumber(XElement element, string attributeName, out double value) =>
        double.TryParse(element.Attribute(attributeName)?.Value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value);
}

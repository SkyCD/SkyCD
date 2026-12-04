using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;

namespace SkyCD.UI.Icons;

/// <summary>
/// Renders the bundled service-provider brand artwork (issue #2420) as flat solid-filled geometry.
/// The assets carry their own brand colors, so one drawing reads on both the light and dark themes.
/// A missing or unreadable asset returns <see langword="null"/> so callers keep their neutral glyph
/// fallback instead of showing a broken icon.
/// </summary>
public static class ProviderBrandIcons
{
    private const string ResourcePrefix = "SkyCD.UI.Icons.Brands.";
    private const string ResourceExtension = ".svg";

    // Avalonia picks the fill rule with the leading "F": F1 is non-zero winding, F0 is even-odd.
    private const string NonZeroFillRule = "F1 ";
    private const string EvenOddFillRule = "F0 ";

    private static readonly Lazy<IReadOnlyDictionary<string, Lazy<DrawingImage?>>> Artwork =
        new(DiscoverArtwork);

    /// <summary>The brand identifiers that have a bundled asset, such as <c>deepl</c>.</summary>
    public static IReadOnlyCollection<string> KnownBrands => Artwork.Value.Keys.ToArray();

    /// <summary>
    /// Returns the drawing for a brand identifier, or <see langword="null"/> when the brand is unknown
    /// or its asset cannot be rendered.
    /// </summary>
    public static DrawingImage? TryCreate(string? brand)
    {
        if (string.IsNullOrWhiteSpace(brand))
        {
            return null;
        }

        return Artwork.Value.TryGetValue(brand.Trim(), out var artwork) ? artwork.Value : null;
    }

    private static IReadOnlyDictionary<string, Lazy<DrawingImage?>> DiscoverArtwork()
    {
        var assembly = typeof(ProviderBrandIcons).Assembly;
        var artwork = new Dictionary<string, Lazy<DrawingImage?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !resource.EndsWith(ResourceExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var brand = resource[ResourcePrefix.Length..^ResourceExtension.Length];
            artwork[brand] = new Lazy<DrawingImage?>(() => ReadArtwork(assembly, resource));
        }

        return artwork;
    }

    private static DrawingImage? ReadArtwork(System.Reflection.Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName);
        return stream is null ? null : CreateDrawing(stream);
    }

    private static DrawingImage? CreateDrawing(Stream stream)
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
                if (!TryAddLayer(drawing, element))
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

    private static bool TryAddLayer(DrawingGroup drawing, XElement element)
    {
        var name = element.Name.LocalName;
        if (name is "title" or "desc" or "defs")
        {
            return true;
        }

        if (element.Attribute("fill")?.Value is not { Length: > 1 } fill || fill[0] != '#')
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

        var fillRule = string.Equals(element.Attribute("fill-rule")?.Value, "evenodd",
            StringComparison.OrdinalIgnoreCase)
            ? EvenOddFillRule
            : NonZeroFillRule;

        drawing.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.Parse(fill)),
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

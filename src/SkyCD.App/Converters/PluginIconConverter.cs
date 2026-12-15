using System;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using Avalonia.Data.Converters;
using SkyCD.Imaging.Converters;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;

namespace SkyCD.App.Converters;

public sealed class PluginIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var iconKey = value is MarketplacePluginItem item ? item.IconKey : value as string;
        var artwork = value is MarketplacePluginItem plugin ? BitmapBytesConverter.Decode(plugin.Package.IconPng) : null;
        if ((artwork ?? ResolveKey(iconKey)) is { } source)
        {
            var image = new Image { Source = source };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            return image;
        }

        return value is MarketplacePluginItem || PluginIconKey.IsGlyph(iconKey)
            ? new PackIconControl { Kind = ResolveGlyph(iconKey) }
            : null;
    }

    private static IImage? ResolveKey(string? iconKey)
    {
        if (string.IsNullOrEmpty(iconKey) || PluginIconKey.IsGlyph(iconKey))
        {
            return null;
        }

        try
        {
            return CatalogIconConverter.Resolve(iconKey);
        }
        catch
        {
            // A plugin-specific icon must never break the plugin list.
            return null;
        }
    }

    private static PackIconLucideKind ResolveGlyph(string? key)
    {
        if (!PluginIconKey.IsGlyph(key))
        {
            return PackIconLucideKind.Puzzle;
        }

        var name = key![PluginIconKey.GlyphPrefix.Length..];
        if (string.IsNullOrWhiteSpace(name))
        {
            return PackIconLucideKind.Puzzle;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            if (character is '-' or '_' or ' ')
            {
                continue;
            }

            builder.Append(character);
        }

        return builder.Length > 0 &&
               !char.IsDigit(builder[0]) &&
               Enum.TryParse(builder.ToString(), ignoreCase: true, out PackIconLucideKind kind) &&
               Enum.IsDefined(kind)
            ? kind
            : PackIconLucideKind.Puzzle;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

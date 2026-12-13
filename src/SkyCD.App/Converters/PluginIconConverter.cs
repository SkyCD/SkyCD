using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.Imaging.Converters;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;

namespace SkyCD.App.Converters;

public sealed class PluginIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MarketplacePluginItem plugin)
        {
            return BitmapBytesConverter.Decode(plugin.Package.IconPng) ??
                   ResolveKey(plugin.IconKey);
        }

        return ResolveKey(value as string);
    }

    private static object? ResolveKey(string? iconKey)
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

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

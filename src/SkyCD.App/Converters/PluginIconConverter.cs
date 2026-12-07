using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;

namespace SkyCD.App.Converters;

public sealed class PluginIconConverter : IValueConverter
{
    private readonly PluginBitmapConverter bitmapConverter = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MarketplacePluginItem plugin)
        {
            return bitmapConverter.Convert(plugin.Package.IconPng, targetType, parameter, culture) ??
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

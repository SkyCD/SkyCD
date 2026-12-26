using System;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.App.Icons;
using SkyCD.Imaging.Converters;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Exceptions;

namespace SkyCD.App.Converters;

public sealed class IconConverter : IValueConverter
{
    // 400-grade tints stay legible on the dark shell while keeping the sheet colorful.
    private static readonly IBrush[] PackPalette =
    [
        CreateBrush("#F87171"), CreateBrush("#FB923C"), CreateBrush("#FBBF24"), CreateBrush("#34D399"),
        CreateBrush("#22D3EE"), CreateBrush("#60A5FA"), CreateBrush("#A78BFA"), CreateBrush("#F472B6"),
        CreateBrush("#84CC16"), CreateBrush("#2DD4BF"), CreateBrush("#E879F9"), CreateBrush("#FCD34D")
    ];

    private readonly Func<object?, object?, object?> convert;

    private IconConverter(Func<object?, object?, object?> convert)
    {
        this.convert = convert;
    }

    public static IconConverter Catalog { get; } = new(static (value, parameter) =>
        CatalogIconResolver.Resolve(value?.ToString(),
            parameter is int pixelSize ? pixelSize : CatalogIconResolver.DefaultIconSize));

    public static IconConverter Menu { get; } = new(static (value, _) => ConvertMenu(value));

    public static IconConverter Marketplace { get; } = new(static (value, _) => ConvertMarketplace(value));

    public static IconConverter StatusBadge { get; } = new(static (value, _) => ConvertStatus(value, usePackColor: false));

    public static IconConverter StatusPickerTile { get; } = new(static (value, _) => ConvertStatus(value, usePackColor: true));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => convert(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Control? ConvertStatus(object? value, bool usePackColor) =>
        value is string key
            ? StatusIconResolver.CreateControl(key, usePackColor ? PackPalette[GetPackColorIndex(key)] : null)
            : null;

    private static object? ConvertMenu(object? value)
    {
        if (value is byte[] bytes)
        {
            try
            {
                return IconArtworkResolver.Shared.ResolveImage(bytes) is IImage image ? new Image { Source = image } : null;
            }
            catch (PluginIconResolutionException)
            {
                return null;
            }
        }

        if (value is not StatusMenuIcon statusIcon)
        {
            return value;
        }

        return StatusIconResolver.CreateControl(statusIcon.IconGlyph,
            StatusIconResolver.ResolveBrush(statusIcon.IconColor), size: 14);
    }

    private static Control? ConvertMarketplace(object? value)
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
            return CatalogIconResolver.Resolve(iconKey);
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

    private static int GetPackColorIndex(string key)
    {
        var separator = key.IndexOf(':');
        var pack = separator > 0 ? key[..separator] : key;
        var hash = 2166136261u;
        foreach (var character in pack.ToUpperInvariant())
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return (int)(hash % (uint)PackPalette.Length);
    }

    private static IBrush CreateBrush(string color) => new SolidColorBrush(Color.Parse(color));
}

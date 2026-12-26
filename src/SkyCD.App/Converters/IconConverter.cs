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

    public static IconConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            IImage image when typeof(IImage).IsAssignableFrom(targetType) => image,
            string or null when typeof(IImage).IsAssignableFrom(targetType) =>
                CatalogIconResolver.Resolve((string?)value,
                    parameter is int pixelSize ? pixelSize : CatalogIconResolver.DefaultIconSize),
            string key when targetType == typeof(IBrush) => PackPalette[GetPackColorIndex(key)],
            string key => StatusIconResolver.CreateControl(key),
            char symbol => symbol.ToString(),
            byte[] artwork => ConvertArtwork(artwork),
            StatusMenuIcon status => StatusIconResolver.CreateControl(status.IconGlyph,
                StatusIconResolver.ResolveBrush(status.IconColor), size: 14),
            MarketplacePluginItem plugin => ConvertMarketplace(plugin),
            _ => value
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Image? ConvertArtwork(byte[] bytes)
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

    private static Control ConvertMarketplace(MarketplacePluginItem plugin)
    {
        var artwork = BitmapBytesConverter.Decode(plugin.Package.IconPng);
        if ((artwork ?? ResolveKey(plugin.IconKey)) is { } source)
        {
            var image = new Image { Source = source };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            return image;
        }

        return new PackIconControl { Kind = ResolveGlyph(plugin.IconKey) };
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

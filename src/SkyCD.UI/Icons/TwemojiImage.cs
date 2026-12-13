using System;
using System.Collections.Concurrent;
using System.Xml.Linq;
using Avalonia.Media;
using Avalonia.Svg.Skia;
using IconifyBundle;
using SkyCD.Lookup.Twemoji;

namespace SkyCD.UI.Icons;

/// <summary>Resolves and caches Twemoji images for Avalonia controls.</summary>
public static class TwemojiImage
{
    private static readonly ConcurrentDictionary<(string Pack, string Name), Lazy<IImage>> Images = new();

    public static IImage? Find(string emoji) =>
        TwemojiAssetCatalog.FindByEmoji(emoji) is { } icon ? Create(icon) : null;

    public static IImage Create(Icon icon) =>
        Images.GetOrAdd((icon.Prefix, icon.Name), static (_, artwork) => new(() => Render(artwork)), icon).Value;

    public static IImage GetTwemoji(string name, Func<Icon> load) =>
        Images.GetOrAdd(("twemoji", name), static (_, getIcon) => new(() => Render(getIcon())), load).Value;

    private static IImage Render(Icon icon)
    {
        var svg = icon.Svg;
        try
        {
            return TwemojiArtwork.CreateDrawing(XElement.Parse(svg), icon.Width, icon.Height, icon.Name);
        }
        catch (UnsupportedTwemojiArtworkException)
        {
            return new SvgImage { Source = SvgSource.LoadFromSvg(svg) };
        }
    }
}

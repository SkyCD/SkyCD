using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Avalonia.Media;
using Avalonia.Svg.Skia;
using IconifyBundle;
using SkyCD.App.Converters;
using SkyCD.Icons;
using SkyCD.Lookup.Twemoji;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Services;

namespace SkyCD.App.Icons;

internal sealed class IconArtworkResolver : IPluginIconResolver
{
    private static readonly ConcurrentDictionary<(string Pack, string Name), Lazy<IImage>> EmojiImages = new();

    // Plugin artwork can be released when its reference is no longer used.
    private static readonly ConditionalWeakTable<byte[], Lazy<IImage?>> PluginImages = new();

    private static readonly ConditionalWeakTable<Assembly, Lazy<IImage?>> AssemblyImages = new();

    public static IconArtworkResolver Shared { get; } = new();

    private IconArtworkResolver()
    {
    }

    public object ResolveEmoji(string emoji) =>
        TwemojiAssetCatalog.FindByEmoji(emoji) is { } icon
            ? Create(icon)
            : throw new PluginIconResolutionException(emoji);

    public object ResolveImage(byte[] encodedImage) =>
        PluginImages.GetValue(encodedImage, static bytes => new(() => PluginBitmapConverter.Decode(bytes))).Value
        ?? throw new PluginIconResolutionException("encoded artwork");

    public object ResolvePluginIcon<T>()
    {
        var assembly = typeof(T).Assembly;
        return AssemblyImages.GetValue(assembly, static owner => new(() =>
            PluginIconResolver.Resolve(owner) is { } encoded ? PluginBitmapConverter.Decode(encoded) : null)).Value
            ?? throw new PluginIconResolutionException(assembly.GetName().Name ?? typeof(T).Name);
    }

    internal static IImage Create(Icon icon) =>
        EmojiImages.GetOrAdd((icon.Prefix, icon.Name), static (_, artwork) => new(() => Render(artwork)), icon).Value;

    internal static IImage GetTwemoji(string name, Func<Icon> load) =>
        EmojiImages.GetOrAdd(("twemoji", name), static (_, getIcon) => new(() => Render(getIcon())), load).Value;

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

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using IconifyBundle;
using SkyCD.Imaging;
using SkyCD.Imaging.Converters;
using SkyCD.Lookup.Twemoji;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Presentation.Icons;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Exceptions;

namespace SkyCD.App.Icons;

internal sealed class IconArtworkResolver : IPluginIconResolver
{
    // Encoded artwork can be released when its reference is no longer used.
    private static readonly WeakImageCache<byte[]> Images = new();
    private static readonly ConcurrentDictionary<Color, WeakImageCache<byte[]>> ThemedImages = new();

    private static readonly WeakImageCache<Assembly> AssemblyImages = new();

    public static IconArtworkResolver Shared { get; } = new();

    private IconArtworkResolver()
    {
    }

    public object ResolveEmoji(string emoji) =>
        TwemojiAssetCatalog.FindByEmoji(emoji) is { } icon
            ? Create(icon)
            : throw new PluginIconResolutionException(emoji);

    public object ResolveImage(byte[] encodedImage) =>
        TryResolveImage(encodedImage)
        ?? throw new PluginIconResolutionException("encoded artwork");

    public object ResolvePluginIcon<T>()
    {
        var assembly = typeof(T).Assembly;
        return AssemblyImages.GetOrLoad(assembly, static owner =>
            PluginIconResolver.Resolve(owner) is { } encoded ? BitmapBytesConverter.Decode(encoded) : null)
            ?? throw new PluginIconResolutionException(assembly.GetName().Name ?? typeof(T).Name);
    }

    internal static IImage Create(Icon icon) =>
        TryResolveImage(IconArtworkBytes.Get(icon)) ?? throw new PluginIconResolutionException(icon.Name);

    internal static IImage? TryResolveImage(byte[]? artwork)
    {
        if (artwork is null || artwork.Length == 0)
        {
            return null;
        }

        if (artwork.AsSpan().IndexOf("currentColor"u8) < 0)
        {
            return Images.GetOrLoad(artwork, static bytes => ArtworkRenderer.DecodeArtwork(bytes));
        }

        var application = Application.Current;
        var variant = application?.ActualThemeVariant;
        var color = application is not null && application.TryGetResource("ThemeForegroundBrush", variant, out var resource)
            && resource is ISolidColorBrush brush
            ? brush.Color
            : variant == ThemeVariant.Dark ? Colors.White : Colors.Black;
        var cache = ThemedImages.GetOrAdd(color, static _ => new());
        return cache.GetOrLoad(artwork, bytes =>
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return (IImage?)ArtworkRenderer.TryLoadFlatSvg(stream, color) ?? ArtworkRenderer.DecodeArtwork(bytes);
        });
    }
}

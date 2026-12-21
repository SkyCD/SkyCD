using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.Imaging;
using SkyCD.Imaging.Converters;
using SkyCD.Lookup.Twemoji;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Services;
using SkyCD.SDK.Services.Exceptions;

namespace SkyCD.App.Icons;

internal sealed class IconArtworkResolver : IPluginIconResolver
{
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
        PluginImages.GetValue(encodedImage, static bytes => new(() => ArtworkRenderer.DecodeArtwork(bytes))).Value
        ?? throw new PluginIconResolutionException("encoded artwork");

    public object ResolvePluginIcon<T>()
    {
        var assembly = typeof(T).Assembly;
        return AssemblyImages.GetValue(assembly, static owner => new(() =>
            PluginIconResolver.Resolve(owner) is { } encoded ? BitmapBytesConverter.Decode(encoded) : null)).Value
            ?? throw new PluginIconResolutionException(assembly.GetName().Name ?? typeof(T).Name);
    }

    internal static IImage Create(Icon icon) =>
        ArtworkRenderer.GetOrLoad(icon.Prefix, icon.Name, () => ArtworkRenderer.LoadSvg(icon.Svg));

    internal static IImage GetTwemoji(string name, Func<Icon> load) =>
        ArtworkRenderer.GetOrLoad("twemoji", name, () => ArtworkRenderer.LoadSvg(load().Svg));
}

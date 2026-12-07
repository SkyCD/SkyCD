using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.App.Converters;
using SkyCD.Icons;
using SkyCD.SDK.Services;

namespace SkyCD.App.Icons;

internal sealed class IconArtworkResolver : IPluginIconResolver
{
    private static readonly ConcurrentDictionary<(string Pack, string Name), Lazy<DrawingImage>> EmojiImages = new();

    // Plugin artwork can be released when its reference is no longer used.
    private static readonly ConditionalWeakTable<byte[], Lazy<IImage?>> PluginImages = new();

    public static IconArtworkResolver Shared { get; } = new();

    private IconArtworkResolver()
    {
    }

    public object ResolveEmoji(string emoji) =>
        FindEmoji(emoji) ?? throw new PluginIconResolutionException(emoji);

    public object ResolveImage(byte[] encodedImage) =>
        PluginImages.GetValue(encodedImage, static bytes => new(() => PluginBitmapConverter.Decode(bytes))).Value
        ?? throw new PluginIconResolutionException("encoded artwork");

    private static DrawingImage? FindEmoji(string emoji) =>
        // Variation Selector-16 asks for emoji presentation and does not change the artwork.
        emoji.Replace("\uFE0F", "", StringComparison.Ordinal) switch
        {
            "📂" => GetTwemoji("open-file-folder", static () => Twemoji.OpenFileFolder),
            "🔒" => GetTwemoji("locked", static () => Twemoji.Locked),
            "🔑" => GetTwemoji("key", static () => Twemoji.Key),
            "🖥" => GetTwemoji("desktop-computer", static () => Twemoji.DesktopComputer),
            "🌐" => GetTwemoji("globe-with-meridians", static () => Twemoji.GlobeWithMeridians),
            "🛡" => GetTwemoji("shield", static () => Twemoji.Shield),
            _ => null,
        };

    internal static DrawingImage Create(Icon icon) =>
        EmojiImages.GetOrAdd((icon.Prefix, icon.Name), static (_, artwork) => new(() => Render(artwork)), icon).Value;

    internal static DrawingImage GetTwemoji(string name, Func<Icon> load) =>
        EmojiImages.GetOrAdd(("twemoji", name), static (_, getIcon) => new(() => Render(getIcon())), load).Value;

    private static DrawingImage Render(Icon icon) =>
        TwemojiArtwork.CreateDrawing(XElement.Parse(icon.Svg), icon.Width, icon.Height, icon.Name);
}

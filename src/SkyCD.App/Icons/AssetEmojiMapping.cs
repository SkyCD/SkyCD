using System;
using System.Collections.Generic;
using Avalonia.Media;
using SkyCD.Lookup.Twemoji;

namespace SkyCD.App.Icons;

/// <summary>
/// The real-emoji variant of every legacy raster image in <c>Assets/</c> (issue #3129). Each entry maps a
/// packaged asset path to the real emoji that replaces it, resolved through the shared Twemoji lookup, so
/// every image the application used to load as a bitmap paints colored Twemoji artwork instead.
/// </summary>
/// <remarks>
/// Window chrome (<c>Assets/skycd.ico</c>) is deliberately not mapped: the operating system window and
/// taskbar icon must be an <c>.ico</c> file, which no emoji artwork can replace.
/// </remarks>
internal static class AssetEmojiMapping
{
    /// <summary>The asset the default file icon replaces.</summary>
    public const string DefaultFileIconAsset = "/Assets/add-from-media.png";

    private static readonly IReadOnlyDictionary<string, string> EmojiByAsset =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DefaultFileIconAsset] = "💿",
            ["/Assets/add-from-folder.png"] = "📁",
            ["/Assets/add-from-internet.png"] = "🌍",
            ["/Assets/capture-camera.png"] = "📹",
            ["/Assets/new.png"] = "📄",
            ["/Assets/open.png"] = "📂",
            ["/Assets/save.png"] = "💾",
            ["/Assets/network-folder.ico"] = "🗃",
        };

    /// <summary>Every asset path that has an emoji variant.</summary>
    public static IEnumerable<string> AssetPaths => EmojiByAsset.Keys;

    /// <summary>The real emoji replacing an asset path.</summary>
    public static string EmojiFor(string assetPath) => EmojiByAsset[assetPath];

    /// <summary>
    /// The colored Twemoji artwork for an asset path, or null when the path has no emoji variant.
    /// </summary>
    public static IImage? Load(string assetPath)
    {
        if (!EmojiByAsset.TryGetValue(assetPath, out var emoji))
        {
            return null;
        }

        return TwemojiAssetCatalog.FindByEmoji(emoji) is { } icon ? IconArtworkResolver.Create(icon) : null;
    }
}

using Avalonia.Media;
using IconifyBundle;
using SkyCD.Lookup.Twemoji;
using SkyCD.UI.Localization;

namespace SkyCD.App.Icons;

/// <summary>Resolves the Twemoji flag for a language pack's country.</summary>
internal static class TwemojiFlagArtwork
{
    /// <summary>The flag a flag emoji paints, or the globe when it names no country of the set.</summary>
    public static IImage Paint(string? flag) =>
        ResolveIcon(flag) is { } icon
            ? IconArtworkResolver.Create(icon)
            : IconArtworkResolver.GetTwemoji("globe-with-meridians", static () => Twemoji.GlobeWithMeridians);

    /// <summary>The flag artwork a flag emoji names, or null when the set carries no such country.</summary>
    internal static Icon? ResolveIcon(string? flag) =>
        flag is not null && CultureFlags.RegionFromFlag(flag) is not null
            ? TwemojiAssetCatalog.FindByEmoji(flag)
            : null;
}

using Avalonia.Media;
using IconifyBundle;

namespace SkyCD.App.Icons;

/// <summary>
/// The colored Twemoji artwork of the Add To List source selector (issue #1099), converted from the emoji by
/// the same <see cref="IconArtworkResolver"/> pipeline the toolbar icons and language flags use.
/// </summary>
public static class SourceIcons
{
    public static IImage Media { get; } = IconArtworkResolver.Create(Twemoji.OpticalDisk);

    public static IImage Folder { get; } = IconArtworkResolver.Create(Twemoji.FileFolder);

    public static IImage Internet { get; } = IconArtworkResolver.Create(Twemoji.GlobeShowingEuropeAfrica);

    public static IImage TitleOnly { get; } = IconArtworkResolver.Create(Twemoji.LetterT);

    public static IImage Account { get; } = IconArtworkResolver.Create(Twemoji.BustInSilhouette);

    public static IImage Capture { get; } = IconArtworkResolver.Create(Twemoji.VideoCamera);
}

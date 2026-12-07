using Avalonia.Media;
using IconifyBundle;

namespace SkyCD.App.Icons;

/// <summary>
/// The colored Twemoji artwork of the Add To List source selector (issue #1099), converted from the emoji by
/// the same <see cref="IconArtworkResolver"/> pipeline the toolbar icons and language flags use.
/// </summary>
public static class SourceIcons
{
    public static DrawingImage Media { get; } = IconArtworkResolver.Create(Twemoji.OpticalDisk);

    public static DrawingImage Folder { get; } = IconArtworkResolver.Create(Twemoji.FileFolder);

    public static DrawingImage Internet { get; } = IconArtworkResolver.Create(Twemoji.GlobeShowingEuropeAfrica);

    public static DrawingImage TitleOnly { get; } = IconArtworkResolver.Create(Twemoji.LetterT);

    public static DrawingImage Account { get; } = IconArtworkResolver.Create(Twemoji.BustInSilhouette);

    public static DrawingImage Capture { get; } = IconArtworkResolver.Create(Twemoji.VideoCamera);
}

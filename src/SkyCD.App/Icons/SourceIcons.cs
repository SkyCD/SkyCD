using Avalonia.Media;
using IconifyBundle;

namespace SkyCD.App.Icons;

/// <summary>
/// The colored Twemoji artwork of the Add To List source selector (issue #1099), converted from the emoji by
/// the same <see cref="IconifyArtwork"/> pipeline the toolbar icons and language flags use.
/// </summary>
public static class SourceIcons
{
    public static DrawingImage Media { get; } = IconifyArtwork.Create(Twemoji.OpticalDisk);

    public static DrawingImage Folder { get; } = IconifyArtwork.Create(Twemoji.FileFolder);

    public static DrawingImage Internet { get; } = IconifyArtwork.Create(Twemoji.GlobeShowingEuropeAfrica);

    public static DrawingImage TitleOnly { get; } = IconifyArtwork.Create(Twemoji.LetterT);

    public static DrawingImage Account { get; } = IconifyArtwork.Create(Twemoji.BustInSilhouette);

    public static DrawingImage Capture { get; } = IconifyArtwork.Create(Twemoji.VideoCamera);
}

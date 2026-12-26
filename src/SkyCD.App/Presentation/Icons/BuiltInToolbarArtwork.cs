using IconifyBundle;

namespace SkyCD.Presentation.Icons;

/// <summary>Encoded artwork for the built-in toolbar commands.</summary>
internal static class BuiltInToolbarArtwork
{
    public static byte[] NewCatalog => IconArtworkBytes.Get(Twemoji.PageFacingUp);
    public static byte[] OpenCatalog => IconArtworkBytes.Get(Twemoji.OpenFileFolder);
    public static byte[] SaveCatalog => IconArtworkBytes.Get(Twemoji.FloppyDisk);
    public static byte[] SaveCatalogAs => IconArtworkBytes.Get(Twemoji.Memo);
    public static byte[] Undo => IconArtworkBytes.Get(Twemoji.RightArrowCurvingLeft);
    public static byte[] Redo => IconArtworkBytes.Get(Twemoji.LeftArrowCurvingRight);
    public static byte[] DeleteItem => IconArtworkBytes.Get(Twemoji.Wastebasket);
    public static byte[] Properties => IconArtworkBytes.Get(Twemoji.IdentificationCard);
    public static byte[] ViewTiles => IconArtworkBytes.Get(Twemoji.FramedPicture);
    public static byte[] ViewDetails => IconArtworkBytes.Get(Twemoji.CardIndexDividers);
    public static byte[] Refresh => IconArtworkBytes.Get(Twemoji.ClockwiseVerticalArrows);
    public static byte[] Find => IconArtworkBytes.Get(Twemoji.MagnifyingGlassTiltedLeft);
    public static byte[] AdvancedFind => IconArtworkBytes.Get(Twemoji.Telescope);
    public static byte[] Options => IconArtworkBytes.Get(Twemoji.Gear);

    public static byte[] AddItem => IconArtworkBytes.Get(Twemoji.NewButton);
    public static byte[] ViewSmallIcons => IconArtworkBytes.Get(Twemoji.SmallBlueDiamond);
    public static byte[] ViewLargeIcons => IconArtworkBytes.Get(Twemoji.LargeBlueDiamond);
    public static byte[] ViewList => IconArtworkBytes.Get(Twemoji.Clipboard);
    public static byte[] StatusBar => IconArtworkBytes.Get(Twemoji.Information);
}

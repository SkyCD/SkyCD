using System.Text;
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

    // These existing 16x16 monochrome drawings use the active theme foreground.
    public static byte[] AddItem { get; } = Glyph(
        "M7,0.5 L8,0.5 L8,15.5 L7,15.5 Z M0.5,7 L15.5,7 L15.5,8 L0.5,8 Z");

    public static byte[] ViewSmallIcons { get; } = Glyph(
        "M0.5,0.5 L4.5,0.5 L4.5,4.5 L0.5,4.5 Z M6.5,1.5 L15.5,1.5 L15.5,2.5 L6.5,2.5 Z M6.5,3.5 L13.5,3.5 L13.5,4.5 L6.5,4.5 Z M0.5,5.5 L4.5,5.5 L4.5,9.5 L0.5,9.5 Z M6.5,6.5 L15.5,6.5 L15.5,7.5 L6.5,7.5 Z M6.5,8.5 L13.5,8.5 L13.5,9.5 L6.5,9.5 Z M0.5,10.5 L4.5,10.5 L4.5,14.5 L0.5,14.5 Z M6.5,11.5 L15.5,11.5 L15.5,12.5 L6.5,12.5 Z M6.5,13.5 L11.5,13.5 L11.5,14.5 L6.5,14.5 Z");

    public static byte[] ViewLargeIcons { get; } = Glyph(
        "M0.5,0.5 L7.5,0.5 L7.5,6.5 L0.5,6.5 Z M9.5,2.5 L15.5,2.5 L15.5,4.5 L9.5,4.5 Z M0.5,8.5 L7.5,8.5 L7.5,15.5 L0.5,15.5 Z M9.5,8.5 L14.5,8.5 L14.5,10.5 L9.5,10.5 Z M9.5,12.5 L12.5,12.5 L12.5,14.5 L9.5,14.5 Z");

    public static byte[] ViewList { get; } = Glyph(
        "M3.5,0.5 L5.5,0.5 L5.5,2.5 L3.5,2.5 Z M8.5,0.5 L15.5,0.5 L15.5,2.5 L8.5,2.5 Z M3.5,5.5 L5.5,5.5 L5.5,8.5 L3.5,8.5 Z M8.5,5.5 L12.5,5.5 L12.5,8.5 L8.5,8.5 Z M3.5,10.5 L5.5,10.5 L5.5,13.5 L3.5,13.5 Z M8.5,10.5 L15.5,10.5 L15.5,13.5 L8.5,13.5 Z");

    public static byte[] StatusBar { get; } = Glyph(
        "M0.5,1.5 L15.5,1.5 L15.5,14.5 L0.5,14.5 Z M0.5,1.5 L15.5,1.5 L15.5,9.5 L0.5,9.5 Z");

    private static byte[] Glyph(string path) => Encoding.UTF8.GetBytes($"""
        <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 16 16">
            <path fill="currentColor" fill-rule="evenodd" d="{path}"/>
        </svg>
        """);
}

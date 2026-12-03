using System.Xml.Linq;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.Icons;

namespace SkyCD.App.Icons;

internal static class IconifyArtwork
{
    internal static DrawingImage Create(Icon icon) =>
        TwemojiArtwork.CreateDrawing(XElement.Parse(icon.Svg), icon.Width, icon.Height, icon.Name);
}

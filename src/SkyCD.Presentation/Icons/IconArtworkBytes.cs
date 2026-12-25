using System.Collections.Concurrent;
using System.Text;
using IconifyBundle;

namespace SkyCD.Presentation.Icons;

internal static class IconArtworkBytes
{
    private static readonly ConcurrentDictionary<(string Prefix, string Name), byte[]> Artwork = new();

    public static byte[] Get(Icon icon) =>
        Artwork.GetOrAdd((icon.Prefix, icon.Name), static (_, asset) => Encoding.UTF8.GetBytes(asset.Svg), icon);
}

using Avalonia;
using SkyCD.Imaging;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Image decoding bounds for catalog thumbnails and cover art.
/// </summary>
/// <param name="MaxDecodedArtifactBytes">Stored artifacts above this size are reported instead of decoded.</param>
/// <param name="ImageCacheEntries">Decoded images kept before the least recently used one is released.</param>
/// <param name="ImageCacheBytes">Decoded pixel budget across all cached images.</param>
public sealed record MediaPreviewDisplayPolicy(
    long MaxDecodedArtifactBytes = 8 * 1024 * 1024,
    int ImageCacheEntries = 64,
    long ImageCacheBytes = 48 * 1024 * 1024)
{
    /// <summary>Approximate decoded size of one image, used to enforce <see cref="ImageCacheBytes"/>.</summary>
    public static long EstimateDecodedImageBytes(int pixelWidth, int pixelHeight) =>
        BitmapMemory.EstimateBgra32Bytes(new PixelSize(pixelWidth, pixelHeight));
}

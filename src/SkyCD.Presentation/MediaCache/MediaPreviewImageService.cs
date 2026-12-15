using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Decodes saved catalog images and shares a bounded decode cache across the pane and thumbnails.</summary>
public sealed class MediaPreviewImageService : IDisposable
{
    private readonly IPreviewImageDecoder decoder;
    private readonly BoundedAsyncCache<IImage> images;
    private bool isDisposed;

    public MediaPreviewImageService(
        MediaPreviewResolver resolver,
        MediaPreviewDisplayPolicy? policy = null,
        IPreviewImageDecoder? decoder = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        this.decoder = decoder ?? new AvaloniaPreviewImageDecoder();
        Policy = policy ?? resolver.Policy;
        images = new BoundedAsyncCache<IImage>(Policy.ImageCacheEntries, Policy.ImageCacheBytes, Measure);
    }

    public MediaPreviewDisplayPolicy Policy { get; }

    /// <summary>Decoded images currently held.</summary>
    public int CachedImageCount => images.Count;

    /// <summary>Releases every decoded image; used after a refresh may have replaced stored artifacts.</summary>
    public void ClearCache() => images.Clear();

    /// <summary>
    /// Returns the decoded image of a resolved snapshot, or null when the snapshot carries no image payload
    /// or its bytes are unavailable. Decode failures surface as
    /// <see cref="Exceptions.MediaPreviewDecodeException"/> so the caller can show a failed state instead of
    /// an empty pane.
    /// </summary>
    public Task<IImage?> GetImageAsync(EntryPreviewSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ObjectDisposedException.ThrowIf(isDisposed, this);

        if (snapshot.ImageId is not { } cacheKey || snapshot.ImageBytes is not { Length: > 0 } data)
        {
            return Task.FromResult<IImage?>(null);
        }

        return images.GetAsync(
            cacheKey,
            token => decoder.DecodeAsync(data, snapshot.ImageContentType ?? string.Empty, data.LongLength, token),
            cancellationToken);
    }

    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        images.Dispose();
    }

    private static long Measure(IImage image) => image is Avalonia.Media.Imaging.Bitmap bitmap
        ? MediaPreviewDisplayPolicy.EstimateDecodedImageBytes(bitmap.PixelSize.Width, bitmap.PixelSize.Height)
        : 0;
}

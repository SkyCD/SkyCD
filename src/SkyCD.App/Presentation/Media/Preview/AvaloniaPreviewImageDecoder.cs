using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using SkyCD.Imaging;
using SkyCD.Presentation.MediaCache.Exceptions;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Platform decoder for stored preview artifacts. Decoding happens on a thread-pool thread so a large or
/// malformed payload can never block navigation, and a payload that produces no pixels is reported as a
/// decode failure rather than shown as a blank preview.
/// </summary>
public sealed class AvaloniaPreviewImageDecoder : IPreviewImageDecoder
{
    public async Task<IImage?> DecodeAsync(
        byte[] data,
        string contentType,
        long declaredLength,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length == 0)
        {
            return null;
        }

        try
        {
            return await BitmapLoader.LoadBytesAsync(data, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new MediaPreviewDecodeException(contentType, declaredLength, exception);
        }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using SkyCD.Documents;
using SkyCD.UI.Controls.Preview;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Displays the thumbnail saved on a catalog document without opening the source.</summary>
public sealed class CatalogThumbnailProvider : IPreviewThumbnailProvider
{
    private readonly MediaPreviewResolver resolver;
    private readonly MediaPreviewImageService images;

    public CatalogThumbnailProvider(MediaPreviewResolver resolver, MediaPreviewImageService images)
    {
        this.resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        this.images = images ?? throw new ArgumentNullException(nameof(images));
    }

    public Task<IImage?> GetThumbnailAsync(object item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        // A cancelled request must not answer, even when the entry has no stored preview and the fast path
        // below would otherwise just return null without ever observing the token.
        cancellationToken.ThrowIfCancellationRequested();

        if (item is not CatalogDocument entry || string.IsNullOrWhiteSpace(entry.Id))
        {
            return Task.FromResult<IImage?>(null);
        }

        var snapshot = resolver.ResolveThumbnail(entry);
        if (snapshot is null)
        {
            return Task.FromResult<IImage?>(null);
        }

        return images.GetImageAsync(snapshot, cancellationToken);
    }
}

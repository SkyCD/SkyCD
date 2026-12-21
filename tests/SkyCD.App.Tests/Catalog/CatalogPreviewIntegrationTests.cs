using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Controls.Preview;
using Xunit;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;

namespace SkyCD.App.Tests;

public sealed class CatalogPreviewIntegrationTests
{
    [Fact]
    public void DocumentPreview_UsesTheStoredThumbnailAndKeepsTheExcerptAsMetadata()
    {
        var entry = new CatalogDocument { Id = "notes", Name = "notes.txt", Type = CatalogDocumentType.File };
        byte[] image = [0xff, 0xd8, 0xff, 0xe0];
        entry.Properties[KnownPropertyKeys.Thumbnail] = image;
        entry.Properties[KnownPropertyKeys.TextExcerpt] = "readable excerpt";
        var resolver = new MediaPreviewResolver();

        var pane = resolver.Resolve(entry);
        Assert.True(pane.HasPayload);
        Assert.Equal(image, pane.ImageBytes);
        Assert.Contains(pane.Fields, field => field.Key == KnownPropertyKeys.TextExcerpt &&
            Equals(field.Value, "readable excerpt"));
        Assert.Equal(pane.ImageId, resolver.ResolveThumbnail(entry)?.ImageId);
    }

    [Fact]
    public void OversizedImage_IsReportedInsteadOfDecoded()
    {
        var entry = new CatalogDocument { Id = "image", Name = "image.jpg", Type = CatalogDocumentType.File };
        entry.Properties[KnownPropertyKeys.Thumbnail] = new byte[] { 0xff, 0xd8, 0xff, 0xe0 };
        var resolver = new MediaPreviewResolver(new MediaPreviewDisplayPolicy(MaxDecodedArtifactBytes: 2));

        var snapshot = resolver.Resolve(entry);

        Assert.Equal(MediaPreviewState.TooLarge, snapshot.State);
        Assert.False(snapshot.HasPayload);
        Assert.Null(resolver.ResolveThumbnail(entry));
    }
}

using System.Threading;
using SkiaSharp;
using SkyCD.Plugin.Imaging.Exceptions;
using Xunit;

namespace SkyCD.Plugin.Imaging.Tests;

public sealed class PreviewRenderingTests
{
    [Theory]
    [InlineData(4, 4, 2)]
    [InlineData(16, 8, 4)]
    public void CoverRendersAnOpaqueJpegWithoutUpscaling(int maximumDimension, int width, int height)
    {
        var encoded = CoverImageRenderer.Render(
            CreateTransparentPng(), maximumDimension, 32, 90, "the cover", CancellationToken.None);

        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data);
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        using var bitmap = SKBitmap.Decode(codec);
        Assert.Equal(width, bitmap.Width);
        Assert.Equal(height, bitmap.Height);
        Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));
    }

    [Fact]
    public void CoverRejectsDimensionsAboveItsPixelLimit()
    {
        var exception = Assert.Throws<ImagePixelLimitExceededException>(() => CoverImageRenderer.Render(
            CreateTransparentPng(), 4, 31, 90, "the cover", CancellationToken.None));

        Assert.Equal("the cover decodes to 8x4, above the pixel bound", exception.Message);
    }

    [Fact]
    public void CoverRejectsAnUnrecognizedImageContainer()
    {
        var exception = Assert.Throws<UnrecognizedImageContainerException>(() => CoverImageRenderer.Render(
            [1, 2, 3], 4, 32, 90, "the page", CancellationToken.None));

        Assert.Equal("the page is not a recognized image container", exception.Message);
    }

    [Fact]
    public void DocumentRendersStyledTextAsPngAndCountsExplicitLineBreaksCorrectly()
    {
        using var page = DocumentThumbnailRenderer.TryCreate(200);
        Assert.NotNull(page);
        Assert.Null(page.EncodePng());
        Assert.True(page.TryDrawText("One two\nThree", DocumentTextStyle.Bold));
        Assert.Equal(11, page.DrawnCharacters);

        var encoded = page.EncodePng();
        Assert.NotNull(encoded);
        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data);
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
        Assert.Equal(200, codec.Info.Width);
        Assert.Equal(283, codec.Info.Height);
    }

    private static byte[] CreateTransparentPng()
    {
        using var surface = SKSurface.Create(new SKImageInfo(8, 4));
        surface.Canvas.Clear(SKColors.Transparent);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

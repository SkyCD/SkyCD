using System.IO;
using System.Threading.Tasks;
using SkiaSharp;
using Xunit;
using Resolver = SkyCD.Files.IconResolver.FileIconResolver;

namespace SkyCD.App.Tests;

public sealed class PackagedFileIconResolverTests
{
    [Fact]
    public void ResolveExtension_ReturnsDecodablePngForUnassociatedFileType()
    {
        var png = Resolver.ResolveExtension(".skycd-icon-test", 24);
        Assert.True(png.HasValue);

        using var bitmap = SKBitmap.Decode(png.Value.ToArray());
        Assert.NotNull(bitmap);
        Assert.Equal(24, bitmap.Width);
        Assert.Equal(24, bitmap.Height);
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReadsApplicationIconFromPeResources()
    {
        var png = await Resolver.ExtractExecutableIconAsync(typeof(SkyCD.App.Converters.CatalogIconConverter).Assembly.Location, 48);

        using var bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(48, bitmap.Width);
        Assert.Equal(48, bitmap.Height);
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReturnsNullForNonExecutable()
    {
        var data = new byte[128];
        var png = await Resolver.ExtractExecutableIconAsync(data.Length,
            (offset, length) => new MemoryStream(data, (int)offset, length, writable: false));

        Assert.Null(png);
    }
}

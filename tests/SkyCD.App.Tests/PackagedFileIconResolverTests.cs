using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkiaSharp;
using SkyCD.Files.IconResolver;
using Xunit;
using Resolver = SkyCD.Files.IconResolver.FileIconResolver;

namespace SkyCD.App.Tests;

public sealed class PackagedFileIconResolverTests
{
    [Fact]
    public void ResolveExtension_ReturnsDecodablePngForUnassociatedFileType()
    {
        var png = Resolver.ResolveExtension(".skycd-icon-test", 24);
        Assert.NotNull(png);
        Assert.Equal(IconFileFormat.Png, png.Format);

        using var bitmap = SKBitmap.Decode(png.Data.ToArray());
        Assert.NotNull(bitmap);
        Assert.Equal(24, bitmap.Width);
        Assert.Equal(24, bitmap.Height);
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReadsApplicationIconFromPeResources()
    {
        var path = typeof(SkyCD.App.Converters.CatalogIconConverter).Assembly.Location;
        var defaultIcon = await Resolver.ExtractExecutableIconAsync(path);
        Assert.NotNull(defaultIcon);
        Assert.Equal(IconFileFormat.Ico, defaultIcon.Format);

        var groups = new List<ResolvedIcon>();
        await foreach (var group in Resolver.ExtractExecutableIconsAsync(path))
        {
            groups.Add(group);
        }

        Assert.NotEmpty(groups);
        Assert.True(defaultIcon.Data.Span.SequenceEqual(groups[0].Data.Span));
        using var bitmap = SKBitmap.Decode(defaultIcon.Data.ToArray());
        Assert.NotNull(bitmap);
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

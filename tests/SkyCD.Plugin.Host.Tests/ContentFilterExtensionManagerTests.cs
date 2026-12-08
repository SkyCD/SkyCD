using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.ContentFiltering;
using SkyCD.Plugin.Host.Filtering;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class ContentFilterExtensionManagerTests
{
    private static ContentFilterQuery Query(string name = "photo.png") =>
        new(name, null, 12, "image/png");

    [Fact]
    public async Task ShouldExcludeAsync_NoEnabledFilters_Includes()
    {
        var manager = new ContentFilterExtensionManager([]);

        Assert.False(await manager.ShouldExcludeAsync(Query()));
    }

    [Fact]
    public async Task ShouldExcludeAsync_EnabledFilterExcludes()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(exclude: true)]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_UnionAcrossFilters()
    {
        var manager = new ContentFilterExtensionManager([
            new FakeFilter(exclude: false),
            new FakeFilter(exclude: true)
        ]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_FilterFailureFailsOpen()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(throws: true)]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.False(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_CancellationPropagates()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(exclude: true)]);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            manager.ShouldExcludeAsync(Query(), new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ShouldExcludeAsync_FilterFailureDoesNotSkipLaterFilter()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(throws: true), new FakeFilter(exclude: true)]);

        Assert.True(await manager.ShouldExcludeAsync(Query()));
    }

    private sealed class FakeFilter(bool exclude = false, bool throws = false) : IContentFilterCapability
    {
        public Task<bool> ShouldExcludeAsync(
            ContentFilterQuery query,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (throws)
            {
                throw new InvalidOperationException("filter failed");
            }

            return Task.FromResult(exclude);
        }
    }
}

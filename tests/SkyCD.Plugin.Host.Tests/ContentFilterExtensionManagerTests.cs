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
    public void HasConfiguredFilters_FalseWithoutCapabilities()
    {
        var manager = new ContentFilterExtensionManager([]);

        Assert.False(manager.HasConfiguredFilters);
    }

    [Fact]
    public async Task ShouldExcludeAsync_NoConfiguredFilters_Includes()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: false, exclude: true)]);

        Assert.False(manager.HasConfiguredFilters);
        var result = await manager.ShouldExcludeAsync(Query());

        Assert.False(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_ConfiguredFilterExcludes()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: true, exclude: true)]);

        Assert.True(manager.HasConfiguredFilters);
        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_UnionAcrossFilters()
    {
        var manager = new ContentFilterExtensionManager([
            new FakeFilter(configured: true, exclude: false),
            new FakeFilter(configured: true, exclude: true)
        ]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_FilterFailureFailsOpen()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: true, throws: true)]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.False(result);
    }

    [Fact]
    public async Task ShouldExcludeAsync_CancellationPropagates()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: true, exclude: true)]);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            manager.ShouldExcludeAsync(Query(), new CancellationToken(canceled: true)));
    }

    [Fact]
    public void HasConfiguredFilters_FailingProbeCountsAsUnconfigured()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configuredThrows: true)]);

        Assert.False(manager.HasConfiguredFilters);
    }

    private sealed class FakeFilter(
        bool configured = true,
        bool exclude = false,
        bool throws = false,
        bool configuredThrows = false) : IContentFilterCapability
    {
        public bool IsConfigured => configuredThrows
            ? throw new InvalidOperationException("probe failed")
            : configured;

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

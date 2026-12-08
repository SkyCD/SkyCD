using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.ContentFiltering;
using SkyCD.Plugin.Host.Filtering;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class ContentFilterExtensionManagerTests
{
    private static AiContentFilterQuery Query(string name = "photo.png") =>
        new(name, null, 12, "image/png", "Exclude screenshots", "first");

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

        Assert.False(result.IsExcluded);
    }

    [Fact]
    public async Task ShouldExcludeAsync_ConfiguredFilterExcludes()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: true, exclude: true)]);

        Assert.True(manager.HasConfiguredFilters);
        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result.IsExcluded);
    }

    [Fact]
    public async Task ShouldExcludeAsync_UnionAcrossFilters()
    {
        var manager = new ContentFilterExtensionManager([
            new FakeFilter(configured: true, exclude: false),
            new FakeFilter(configured: true, exclude: true, reason: "second")
        ]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.True(result.IsExcluded);
        Assert.Equal("second", result.Reason);
    }

    [Fact]
    public async Task ShouldExcludeAsync_FilterFailureFailsOpen()
    {
        var manager = new ContentFilterExtensionManager([new FakeFilter(configured: true, throws: true)]);

        var result = await manager.ShouldExcludeAsync(Query());

        Assert.False(result.IsExcluded);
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
        string? reason = null,
        bool throws = false,
        bool configuredThrows = false) : IAiContentFilterCapability
    {
        public bool IsConfigured => configuredThrows
            ? throw new InvalidOperationException("probe failed")
            : configured;

        public Task<AiContentFilterResult> ShouldExcludeAsync(
            AiContentFilterQuery query,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (throws)
            {
                throw new InvalidOperationException("filter failed");
            }

            return Task.FromResult(exclude
                ? AiContentFilterResult.Excluded(reason ?? "excluded")
                : AiContentFilterResult.Included());
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

/// <summary>
/// Issue #3137: the save preflight must surface plugin-reported entry loss, keep
/// catalog-scope items the plugin did not assess, and fall back to the supplied
/// catalog-scope items when assessment itself fails.
/// </summary>
public sealed class FileFormatDataLossAssessmentTests
{
    [Fact]
    public async Task AssessDataLossAsync_MergesPluginLossWithUnassessedCatalogScope()
    {
        var writer = new LossReportingWriter(
        [
            new FileFormatDataLossItem("entries", "size", 2, "big.iso"),
            new FileFormatDataLossItem("entries", "status", 0, null),
        ]);
        var manager = new FileFormatManager([writer]);

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            AsyncEnumerable.Empty<CatalogRecord>(),
            [new FileFormatDataLossItem("collections", "qa-set", 1, "QA Set")],
            CancellationToken.None);

        Assert.Equal(2, loss.Count);
        Assert.Contains(loss, item => item.Category == "entries" && item.Name == "size" && item.AffectedCount == 2);
        Assert.Contains(loss, item => item.Category == "collections" && item.Name == "qa-set");
    }

    [Fact]
    public async Task AssessDataLossAsync_DropsCatalogScopeItemsAlreadyAssessedByThePlugin()
    {
        var writer = new LossReportingWriter(
        [
            new FileFormatDataLossItem("collections", "qa-set", 3, "QA Set"),
        ]);
        var manager = new FileFormatManager([writer]);

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            AsyncEnumerable.Empty<CatalogRecord>(),
            [new FileFormatDataLossItem("collections", "qa-set", 1, "QA Set")],
            CancellationToken.None);

        var assessed = Assert.Single(loss);
        Assert.Equal(3, assessed.AffectedCount);
    }

    [Fact]
    public async Task AssessDataLossAsync_FallsBackToCatalogScopeWhenAssessmentThrows()
    {
        var manager = new FileFormatManager([new ThrowingWriter("Assessment failed.")]);
        var fallback = new[] { new FileFormatDataLossItem("loans", "borrowers", 1, null) };

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            AsyncEnumerable.Empty<CatalogRecord>(),
            fallback,
            CancellationToken.None);

        Assert.Same(fallback, loss);
    }

    private sealed class LossReportingWriter(IReadOnlyList<FileFormatDataLossItem> entryLoss) : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat { get; } =
            new("test", "Test", [".ascd"], ["application/test"], true, true);

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken) =>
            Task.FromResult(entryLoss);

        public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
    }

    private sealed class ThrowingWriter(string message) : IFileWriter
    {

        public FileFormatDescriptor SupportedFormat { get; } =
            new("test", "Test", [".ascd"], ["application/test"], true, true);

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken) =>
            throw new System.InvalidOperationException(message);

        public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
    }
}

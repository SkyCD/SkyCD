using SkyCD.SDK.Database.Catalog;

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Writing;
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
        var report = new FileFormatDataLossCollection();
        report.Add(FileFormatDataLossCategories.EntrySizes, 2);
        report.Add(FileFormatDataLossCategories.EntryStatuses, 0);
        var writer = new LossReportingWriter(report);
        var manager = new FileFormatManager([writer]);

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            new CatalogItemCollection([]),
            Scope("qa-set", 1),
            CancellationToken.None);

        Assert.Equal(2, loss[FileFormatDataLossCategories.EntrySizes]);
        Assert.Equal(0, loss[FileFormatDataLossCategories.EntryStatuses]);
        Assert.Equal(1, loss["qa-set"]);
    }

    [Fact]
    public async Task AssessDataLossAsync_DropsCatalogScopeItemsAlreadyAssessedByThePlugin()
    {
        var writer = new LossReportingWriter(Scope("qa-set", 3));
        var manager = new FileFormatManager([writer]);

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            new CatalogItemCollection([]),
            Scope("qa-set", 1),
            CancellationToken.None);

        Assert.Equal(3, loss["qa-set"]);
    }

    [Fact]
    public async Task AssessDataLossAsync_FallsBackToCatalogScopeWhenAssessmentThrows()
    {
        var manager = new FileFormatManager([new ThrowingWriter("Assessment failed.")]);
        var fallback = Scope("borrowers", 1);

        var loss = await manager.AssessDataLossAsync(
            "test",
            "catalog.ascd",
            new CatalogItemCollection([]),
            fallback,
            CancellationToken.None);

        Assert.Equal(1, loss["borrowers"]);
    }

    private static FileFormatDataLossCollection Scope(string reason, long count)
    {
        var loss = new FileFormatDataLossCollection();
        loss.Add(reason, count);
        return loss;
    }

    private sealed class LossReportingWriter(FileFormatDataLossCollection entryLoss) : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } =
            new("test", "Test", [".ascd"], ["application/test"], true, true);

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult(entryLoss);

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
    }

    private sealed class ThrowingWriter(string message) : IFileWriterCapability
    {

        public FileFormatDescriptor SupportedFormat { get; } =
            new("test", "Test", [".ascd"], ["application/test"], true, true);

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            throw new System.InvalidOperationException(message);

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
    }
}

using SkyCD.Core.Plugins.Runtime.FileFormats;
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

namespace SkyCD.Core.Tests;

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

    [Fact]
    public async Task AssessDataLossAsync_DoesNotMutateTheWritersAssessment()
    {
        var report = new FileFormatDataLossCollection();
        var manager = new FileFormatManager([new LossReportingWriter(report)]);
        var first = await manager.AssessDataLossAsync("test", "catalog.ascd", new CatalogItemCollection([]),
            Scope("First scope", 2), CancellationToken.None);
        var second = await manager.AssessDataLossAsync("test", "catalog.ascd", new CatalogItemCollection([]),
            Scope("Second scope", 3), CancellationToken.None);
        Assert.Equal(0, report.Count);
        Assert.Equal(2, first["First scope"]);
        Assert.False(second.ContainsKey("First scope"));
        Assert.Equal(3, second["Second scope"]);
    }

    [Fact]
    public async Task AssessDataLossAsync_ReportsCatalogPropertiesUnlessWriterAcknowledgesThem()
    {
        var properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
        {
            ["plugin.note"] = "custom value",
            ["skycd.example"] = "internal value"
        };
        var catalog = new CatalogItemCollection([], properties);
        var scope = new FileFormatDataLossCollection();
        var unassessed = new FileFormatManager([new LossReportingWriter(new FileFormatDataLossCollection())]);
        var loss = await unassessed.AssessDataLossAsync("test", "catalog.ascd", catalog, scope, CancellationToken.None);
        Assert.Equal(2, loss[FileFormatDataLossCategories.CatalogMetadata]);

        var acknowledged = new FileFormatDataLossCollection();
        acknowledged.Add(FileFormatDataLossCategories.CatalogMetadata, 0);
        var preserving = new FileFormatManager([new LossReportingWriter(acknowledged)]);
        loss = await preserving.AssessDataLossAsync("test", "catalog.ascd", catalog, scope, CancellationToken.None);
        Assert.False(loss.HasLoss);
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

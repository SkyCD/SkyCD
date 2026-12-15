using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.Staging;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ScanNewItemMetadataTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    public void Dispose() => workspace.Dispose();

    [Fact]
    public void IncludeMetadata_DefaultsToEnabled()
    {
        Assert.True(new AppOptionsDocument().IncludeMetadata);
        Assert.True(new OptionsDialogViewModel(["English"]).IncludeMetadata);
        Assert.True(new OptionsDialogViewModel(["English"]).GetScanOptions().IncludeMetadata);
    }

    [Fact]
    public void LegacyIncludeExtendedInfo_MigratesStoredPreference()
    {
        var disabled = new MutableDocument(AppOptionsDocument.DocumentId);
        disabled.SetBoolean("IncludeExtendedInfo", false);
        Assert.False(DocumentMappingExtensions.FromDocument<AppOptionsDocument>(disabled)!.IncludeMetadata);

        var enabled = new MutableDocument(AppOptionsDocument.DocumentId);
        enabled.SetBoolean("IncludeExtendedInfo", true);
        Assert.True(DocumentMappingExtensions.FromDocument<AppOptionsDocument>(enabled)!.IncludeMetadata);
    }

    [Fact]
    public void PersistedOptions_RoundTripWithoutLegacyKey()
    {
        var options = new AppOptionsDocument { IncludeMetadata = false };
        var stored = options.ToMutableDocument(AppOptionsDocument.DocumentId);

        Assert.False(stored.Contains("IncludeExtendedInfo"));

        var restored = DocumentMappingExtensions.FromDocument<AppOptionsDocument>(stored);
        Assert.NotNull(restored);
        Assert.False(restored.IncludeMetadata);
    }

    [Fact]
    public async Task AddImportedDocuments_WhenIncludeMetadataDisabled_SkipsCollectionAndWarns()
    {
        using var harness = CreateHarness();
        var documents = harness.Scanner.Scan(new FolderScanOptions(harness.Root, TargetParentId: null));
        var progress = new RecordingProgress();

        await harness.ViewModel.AddImportedDocumentsAsync(documents, CancellationToken.None, progress,
            includeMetadata: false);

        var file = Assert.Single(harness.ViewModel.GetAllCatalogEntries(),
            entry => entry.Name == "notes.txt");
        Assert.Empty(harness.ViewModel.MediaCache.GetRecordsForEntry(file.Id));
        Assert.Contains(LocalizationService.Current.Get(AppUiKeys.ScanMetadataSkippedWarning), progress.Warnings);
    }

    [Fact]
    public async Task AddImportedDocuments_WhenIncludeMetadataEnabled_CollectsWithoutSkippedWarning()
    {
        using var harness = CreateHarness();
        var documents = harness.Scanner.Scan(new FolderScanOptions(harness.Root, TargetParentId: null));
        var progress = new RecordingProgress();

        await harness.ViewModel.AddImportedDocumentsAsync(documents, CancellationToken.None, progress,
            includeMetadata: true);

        var file = Assert.Single(harness.ViewModel.GetAllCatalogEntries(),
            entry => entry.Name == "notes.txt");
        Assert.NotEmpty(harness.ViewModel.MediaCache.GetRecordsForEntry(file.Id));
        Assert.DoesNotContain(LocalizationService.Current.Get(AppUiKeys.ScanMetadataSkippedWarning), progress.Warnings);
    }

    [Fact]
    public async Task PublishStagedScan_WhenIncludeMetadataDisabled_SkipsCollection()
    {
        using var harness = CreateHarness();
        var documents = harness.Scanner.Scan(new FolderScanOptions(harness.Root, TargetParentId: null));
        using var staging = new InMemoryScanStagingStore();
        var session = staging.CreateSession();
        staging.StageDocuments(session.SessionId, documents);

        var result = await harness.ViewModel.PublishStagedScanAsync(staging, session.SessionId,
            includeMetadata: false);

        Assert.NotNull(result);
        var file = Assert.Single(harness.ViewModel.GetAllCatalogEntries(),
            entry => entry.Name == "notes.txt");
        Assert.Empty(harness.ViewModel.MediaCache.GetRecordsForEntry(file.Id));
    }

    private sealed class Harness(string root) : IDisposable
    {
        public AppDataSandbox Sandbox { get; } = new();

        public string Root { get; } = root;

        public Container Provider { get; } = new();

        public MainWindowViewModel ViewModel { get; private set; } = null!;

        public FolderCatalogScanner Scanner { get; } = new();

        public Harness Initialize()
        {
            new CouchbaseServiceRegistrator().RegisterServices(Provider);
            ViewModel = MainWindowViewModel.CreateNewCatalog(Provider.Resolve<RepositoryManager>());
            var media = new MediaExtensionManager([new MediaProvider("fixture.text", "1.0.0", new TextCapability())]);
            ViewModel.RefreshMediaServices(media);
            return this;
        }

        public void Dispose()
        {
            ViewModel.Dispose();
            Provider.Dispose();
            Sandbox.Dispose();
        }
    }

    private Harness CreateHarness()
    {
        var root = Path.Combine(workspace.Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "notes.txt"), "scan me!");
        return new Harness(root).Initialize();
    }

    private sealed class TextCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput { get; } = new TestFileGathererOptions("fixture.text", 1) { Extensions = [".txt"] };

        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            var length = (long)properties["Length"];
            await input.Stream.ReadExactlyAsync(new byte[length], cancellationToken);
            return Publish(properties, ("text", "notes"));
        }
    }

    private sealed class RecordingProgress : IOperationProgress
    {
        public List<string> Warnings { get; } = [];

        public void ReportStage(string stageName, double? stagePercentage = null, double? overallPercentage = null,
            long? stageCurrent = null, long? stageTotal = null, long? overallCurrent = null, long? overallTotal = null)
        {
        }

        public void ReportItem(string currentItem, double? stagePercentage = null, double? overallPercentage = null,
            long? stageCurrent = null, long? stageTotal = null, long? overallCurrent = null, long? overallTotal = null)
        {
        }

        public void ReportOverall(double? overallPercentage, long? overallCurrent = null, long? overallTotal = null,
            string? operationTitle = null)
        {
        }

        public void ReportLog(OperationLogLevel level, string message, string? stage = null, string? itemPath = null,
            string? details = null)
        {
        }

        public void ReportInfo(string message, string? itemPath = null, string? stage = null)
        {
        }

        public void ReportWarning(string message, string? itemPath = null, string? stage = null) => Warnings.Add(message);

        public void ReportError(string message, Exception? exception = null, string? itemPath = null, string? stage = null)
        {
        }

        public void ReportSkipped(string itemPath, string reason, string? stage = null)
        {
        }

        public void ReportFailed(string itemPath, string reason, string? stage = null, Exception? exception = null)
        {
        }

        public void Report(OperationProgressReport value)
        {
        }
    }
}

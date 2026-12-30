using SkyCD.Core.Catalog.Persistence;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MediaScanningIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();
    private readonly TestWorkspace workspace = new();

    private string scanTestDirectory => workspace.Root;

    public void Dispose()
    {
        sandbox.Dispose();
        workspace.Dispose();
    }

    private sealed class FakeDriveProvider(IReadOnlyList<MediaDriveInfo> drives) : IMediaDriveProvider
    {
        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() => drives;
        public MediaDriveInfo? GetDrive(string drivePathOrName) => drives.FirstOrDefault(d => d.Name == drivePathOrName || d.RootDirectory == drivePathOrName);
    }

    [Fact]
    public async Task MediaScan_And_AddImportedDocuments_PersistsToCouchbase_AndUpdatesUI_AndReloadsCorrectly()
    {
        // 1. Create media directory structure on disk
        var cdRoot = Path.Combine(scanTestDirectory, "CDDriveRoot");
        Directory.CreateDirectory(cdRoot);
        File.WriteAllText(Path.Combine(cdRoot, "AUTORUN.INF"), "[autorun]\nopen=setup.exe");
        File.WriteAllText(Path.Combine(cdRoot, "setup.exe"), "binary-setup-data");

        var docsDir = Path.Combine(cdRoot, "Manual");
        Directory.CreateDirectory(docsDir);
        File.WriteAllText(Path.Combine(docsDir, "guide.pdf"), "pdf-content-here");

        // 2. Initialize Container and Repositories
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);
        var repositoryManager = provider.Resolve<RepositoryManager>();
        var catalogRepository = (CatalogDocumentRepository)repositoryManager.For<CatalogDocument>();

        foreach (var entry in catalogRepository.CreateDefaultEntries())
        {
            catalogRepository.Save(entry.Id, entry);
        }

        var appOptionsRepository = (AppOptionsDocumentRepository)repositoryManager.For<AppOptionsDocument>();
        var options = appOptionsRepository.GetOrCreateAppOptions();
        options.AppStartCount = 1;
        appOptionsRepository.Save(AppOptionsDocument.DocumentId, options);

        using var viewModel = new MainWindowViewModel(repositoryManager);
        var initialItemCount = viewModel.BrowserItems.Count;
        Assert.False(viewModel.IsDirtyDocument);

        // 3. Setup fake drive provider and scan media
        var fakeDrive = new MediaDriveInfo(
            Name: "D:\\",
            VolumeLabel: "GameDisc_v1",
            RootDirectory: cdRoot,
            DriveType: DriveType.CDRom,
            IsReady: true,
            AvailableFreeSpace: 0,
            TotalFreeSpace: 0,
            TotalSize: 700_000_000,
            DriveFormat: "CDFS");

        var driveProvider = new FakeDriveProvider([fakeDrive]);
        var scanner = new MediaCatalogScanner(driveProvider);
        var scanOptions = new MediaScanOptions(
            DrivePathOrName: "D:\\",
            MediaName: "GameDisc_v1",
            TargetParentId: null,
            RootType: CatalogDocumentType.Media,
            IncludeMediaInfo: true,
            IncludeExtendedInfo: true,
            IncludeSubfolders: true);

        // 4. Add through the same scan and import pipeline as the add dialog.
        var progress = new AddingProgressDialogViewModel { SourceKind = AddingProgressSourceKind.Media, CanCancel = true };
        var pipeline = new CatalogAddPipeline(viewModel, progress, () => true);
        var added = await pipeline.RunAsync(token => pipeline.ScanAndImportAsync(
            (reporter, cancellation) => scanner.ScanDetailed(scanOptions, reporter, cancellation),
            ScanTraversalOptions.Default, options, token));
        progress.FinishCancellation();

        Assert.True(added, viewModel.StatusText);
        Assert.Equal(100, progress.OverallProgressValue);

        Assert.True(viewModel.IsDirtyDocument);

        // Verify root media document in repository
        var allDocs = catalogRepository.GetAll();
        var mediaDoc = Assert.Single(allDocs, doc => doc.Name == "GameDisc_v1" && doc.Type == CatalogDocumentType.Media);
        Assert.Null(mediaDoc.ParentId);
        Assert.Equal("GameDisc_v1", mediaDoc.Properties[KnownPropertyKeys.VolumeLabel]?.ToString());
        Assert.Equal("700000000", mediaDoc.Properties[KnownPropertyKeys.TotalSize]?.ToString());
        Assert.Equal("CDFS", mediaDoc.Properties[KnownPropertyKeys.DriveFormat]?.ToString());

        Assert.Contains(allDocs, doc => doc.Name == "AUTORUN.INF" && doc.Type == CatalogDocumentType.File);
        Assert.Contains(allDocs, doc => doc.Name == "Manual" && doc.Type == CatalogDocumentType.Folder);
        Assert.Contains(allDocs, doc => doc.Name == "guide.pdf" && doc.Type == CatalogDocumentType.File);

        // 5. Verify reloading in a new MainWindowViewModel
        using var reloadedVm = new MainWindowViewModel(repositoryManager);
        var mediaTreeNode = reloadedVm.TreeNodes.FirstOrDefault(node => node.Title == "GameDisc_v1");
        Assert.NotNull(mediaTreeNode);

        reloadedVm.SelectedTreeNode = mediaTreeNode;
        Assert.Equal(3, reloadedVm.BrowserItems.Count); // AUTORUN.INF, setup.exe, Manual
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "AUTORUN.INF");
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "setup.exe");
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "Manual");

        var manualTreeNode = mediaTreeNode.Children.FirstOrDefault(node => node.Title == "Manual");
        Assert.NotNull(manualTreeNode);

        reloadedVm.SelectedTreeNode = manualTreeNode;
        var manualGuideItem = Assert.Single(reloadedVm.BrowserItems);
        Assert.Equal("guide.pdf", manualGuideItem.Name);
    }
}

using SkyCD.Core.Catalog.Persistence;
using SkyCD.SDK.Database.Catalog.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class FolderScanningIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();
    private readonly TestWorkspace workspace = new();

    private string scanTestDirectory => workspace.Root;

    public void Dispose()
    {
        sandbox.Dispose();
        workspace.Dispose();
    }

    [Fact]
    public async Task FirstFolderScan_WithDefaultPlacement_AddsNavigableTreeRoot()
    {
        var filePath = Path.Combine(scanTestDirectory, "inside.txt");
        File.WriteAllText(filePath, "scanned content");
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(provider.Resolve<RepositoryManager>());
        Assert.Empty(viewModel.TreeNodes);

        var parentId = viewModel.ResolveAddToListParentId(
            AddToListTargetPlacement.SelectedFolder, null);
        var scanOptions = new FolderScanOptions(scanTestDirectory, TargetParentId: parentId);
        var progress = new AddingProgressDialogViewModel { SourceKind = AddingProgressSourceKind.Folder, CanCancel = true };
        var pipeline = new CatalogAddPipeline(viewModel, progress, () => true);
        var added = await pipeline.RunAsync(token => pipeline.ScanAndImportAsync((reporter, cancellation) =>
        {
            var result = new FolderCatalogScanner().ScanDetailed(scanOptions, reporter, cancellation);
            reporter.ReportWarning("Metadata unreadable", filePath);
            return result;
        }, ScanTraversalOptions.Default, new AppOptionsDocument { SaveScanErrorsToComments = true }, token));
        progress.FinishCancellation();

        Assert.True(added, viewModel.StatusText);
        var issue = Assert.Single(pipeline.ScanIssues);
        Assert.Equal(filePath, issue.ItemPath);
        Assert.Equal(ScanIssueSeverity.Warning, issue.Severity);

        var root = Assert.Single(viewModel.GetAllCatalogEntries(), entry => entry.Type == CatalogDocumentType.Folder);
        Assert.Null(root.ParentId);
        var node = Assert.Single(viewModel.TreeNodes);
        Assert.Equal(root.Id, node.Key);
        viewModel.SelectedTreeNode = node;
        var file = Assert.Single(viewModel.BrowserItems, item => item.Name == "inside.txt");
        Assert.Equal("Metadata unreadable", file.Properties[KnownPropertyKeys.Comment]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FolderAddDoesNotPublishAfterCancellationOrCatalogChange(bool cancel)
    {
        File.WriteAllText(Path.Combine(scanTestDirectory, "inside.txt"), "scanned content");
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(provider.Resolve<RepositoryManager>());
        var progress = new AddingProgressDialogViewModel { SourceKind = AddingProgressSourceKind.Folder, CanCancel = true };
        var targetIsCurrent = true;
        var pipeline = new CatalogAddPipeline(viewModel, progress, () => targetIsCurrent);
        var scanned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var add = pipeline.RunAsync(token => pipeline.ScanAndImportAsync((reporter, cancellation) =>
        {
            var result = new FolderCatalogScanner().ScanDetailed(new FolderScanOptions(scanTestDirectory), reporter, cancellation);
            scanned.SetResult();
            resume.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return result;
        }, ScanTraversalOptions.Default, new AppOptionsDocument(), token));

        try
        {
            await scanned.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (cancel)
            {
                progress.Cancel();
            }
            else
            {
                targetIsCurrent = false;
            }
        }
        finally
        {
            resume.SetResult();
            await add.WaitAsync(TimeSpan.FromSeconds(10));
            progress.FinishCancellation();
        }

        Assert.False(await add);
        Assert.False(progress.HasErrors);
        Assert.Empty(viewModel.GetAllCatalogEntries());
    }

    [Fact]
    public async Task FolderScan_DistinguishesCatalogRootFromRealLibraryFolder()
    {
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);
        var repositories = provider.Resolve<RepositoryManager>();
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        catalog.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        using var viewModel = new MainWindowViewModel(repositories);

        var rootParent = viewModel.ResolveAddToListParentId(AddToListTargetPlacement.SelectedFolder, null);
        var libraryParent = viewModel.ResolveAddToListParentId(AddToListTargetPlacement.SelectedFolder, "library");
        Assert.Null(rootParent);
        Assert.Equal("library", libraryParent);

        var scanner = new FolderCatalogScanner();
        var atRoot = scanner.Scan(new FolderScanOptions(scanTestDirectory, TargetParentId: rootParent));
        var inLibrary = scanner.Scan(new FolderScanOptions(scanTestDirectory, TargetParentId: libraryParent));
        await viewModel.AddImportedDocumentsAsync(atRoot);
        await viewModel.AddImportedDocumentsAsync(inLibrary);
        Assert.Null(viewModel.GetAllCatalogEntries().Single(entry => entry.Id == atRoot[0].Id).ParentId);
        Assert.Equal("library", viewModel.GetAllCatalogEntries().Single(entry => entry.Id == inLibrary[0].Id).ParentId);
    }

    [Fact]
    public async Task FolderScan_PublishesGatheredCatalogPropertiesAndRegathersOnRescan()
    {
        File.WriteAllText(Path.Combine(scanTestDirectory, "hash.txt"), "hashable content");
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);
        var repositories = provider.Resolve<RepositoryManager>();
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        foreach (var entry in catalog.CreateDefaultEntries()) catalog.Save(entry.Id, entry);
        var optionsRepository = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();
        var options = optionsRepository.GetOrCreateAppOptions();
        options.AppStartCount = 10;
        optionsRepository.Save(AppOptionsDocument.DocumentId, options);
        using var viewModel = new MainWindowViewModel(repositories);
        var capability = new CountingMetadataCapability();
        viewModel.RefreshMediaServices(new MediaExtensionManager([new MediaProvider("hash", "1", capability)]));
        var scanner = new FolderCatalogScanner();
        var scanOptions = new FolderScanOptions(scanTestDirectory, TargetParentId: "library");
        var firstScan = scanner.Scan(scanOptions);
        var firstFile = Assert.Single(firstScan, entry => entry.Type == CatalogDocumentType.File);

        var adding = viewModel.AddImportedDocumentsAsync(firstScan);
        await capability.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(adding.IsCompleted);
        Assert.Null(catalog.Get(firstFile.Id));
        capability.Release();
        await adding.WaitAsync(TimeSpan.FromSeconds(10));
        var cataloged = Assert.IsType<CatalogDocument>(catalog.Get(firstFile.Id));
        Assert.Equal("searchable file body", cataloged.Properties[KnownPropertyKeys.TextExcerpt]);
        Assert.Equal("captured", cataloged.Properties["hash"]);
        Assert.Equal("archive", cataloged.Properties[KnownPropertyKeys.Attributes]);
        var match = Assert.Single(CatalogFindService.Search(catalog.GetAll(), "searchable file body"));
        Assert.Equal(firstFile.Id, match.Document.Id);
        Assert.Equal(1, capability.Calls);

        cataloged.Properties[KnownPropertyKeys.Comment] = "User comment";
        catalog.Save(firstFile.Id, cataloged);
        var secondScan = scanner.Scan(scanOptions);
        var secondFile = Assert.Single(secondScan, entry => entry.Type == CatalogDocumentType.File);
        Assert.NotEqual(firstFile.Id, secondFile.Id);
        await viewModel.AddImportedDocumentsAsync(secondScan);

        Assert.Equal(2, capability.Calls);
        var rescanned = Assert.IsType<CatalogDocument>(catalog.Get(firstFile.Id));
        Assert.Equal("searchable file body", rescanned.Properties[KnownPropertyKeys.TextExcerpt]);
        Assert.Equal("User comment", rescanned.Properties[KnownPropertyKeys.Comment]);
    }

    private sealed class CountingMetadataCapability : FixtureFileGatherer
    {
        private int calls;
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref calls);
        public void Release() => gate.TrySetResult();
        public override TestFileGathererOptions FileOutput { get; } = new TestFileGathererOptions("test.hash", 1) { Extensions = ["*"], ContentTypes = ["*"], Priority = 0, IsOptIn = true };

        public override async Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            Started.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken);
            await input.Stream.ReadAtLeastAsync(new byte[1], 1, throwOnEndOfStream: false, cancellationToken);
            return Publish(properties, ("hash", "captured"), (KnownPropertyKeys.TextExcerpt, "searchable file body"),
                (KnownPropertyKeys.Comment, "Plugin comment"), (KnownPropertyKeys.Attributes, "archive"));
        }
    }

    [Fact]
    public async Task FolderScan_And_AddImportedDocuments_PersistsToCouchbase_AndUpdatesUI()
    {
        // 1. Create directory structure on disk
        var musicDir = Path.Combine(scanTestDirectory, "MusicAlbum");
        Directory.CreateDirectory(musicDir);
        File.WriteAllText(Path.Combine(musicDir, "track1.mp3"), "audio-data-1");
        File.WriteAllText(Path.Combine(musicDir, "track2.mp3"), "audio-data-22");

        var bonusDir = Path.Combine(musicDir, "Bonus");
        Directory.CreateDirectory(bonusDir);
        File.WriteAllText(Path.Combine(bonusDir, "bonus.mp3"), "bonus-audio");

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
        options.AppStartCount = 10;
        appOptionsRepository.Save(AppOptionsDocument.DocumentId, options);

        using var viewModel = new MainWindowViewModel(repositoryManager);
        var initialItemCount = viewModel.BrowserItems.Count;
        Assert.False(viewModel.IsDirtyDocument);

        // 3. Scan folder
        var scanner = new FolderCatalogScanner();
        var scanOptions = new FolderScanOptions(
            FolderPath: musicDir,
            MediaName: "MusicAlbum",
            TargetParentId: viewModel.ResolveAddToListParentId(
                AddToListTargetPlacement.SelectedFolder, "library"),
            RootType: CatalogDocumentType.Folder,
            IncludeSubfolders: true,
            IncludeExtendedInfo: true);

        var scannedDocs = scanner.Scan(scanOptions);
        Assert.Equal(5, scannedDocs.Count); // Root + 2 tracks + Bonus + bonus track

        // 4. Import into ViewModel
        await viewModel.AddImportedDocumentsAsync(scannedDocs);

        Assert.True(viewModel.IsDirtyDocument);
        Assert.Equal(initialItemCount + 1, viewModel.BrowserItems.Count);
        Assert.Contains(viewModel.BrowserItems, item => item.Name == "MusicAlbum");

        // Verify in repository
        var allDocs = catalogRepository.GetAll();
        Assert.Contains(allDocs, doc => doc.Name == "MusicAlbum" && doc.Type == CatalogDocumentType.Folder);
        Assert.Contains(allDocs, doc => doc.Name == "track1.mp3" && doc.Type == CatalogDocumentType.File);
        Assert.Contains(allDocs, doc => doc.Name == "Bonus" && doc.Type == CatalogDocumentType.Folder);
        Assert.Contains(allDocs, doc => doc.Name == "bonus.mp3" && doc.Type == CatalogDocumentType.File);

        // 5. Verify reloading in a new MainWindowViewModel
        using var reloadedVm = new MainWindowViewModel(repositoryManager);
        var libraryNode = reloadedVm.TreeNodes.Single(node => node.Key == "library");
        reloadedVm.SelectedTreeNode = libraryNode;

        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "MusicAlbum");

        var musicAlbumNode = libraryNode.Children.FirstOrDefault(node => node.Title == "MusicAlbum");
        Assert.NotNull(musicAlbumNode);

        reloadedVm.SelectedTreeNode = musicAlbumNode;
        Assert.Equal(3, reloadedVm.BrowserItems.Count); // track1, track2, Bonus
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "track1.mp3");
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "Bonus");
    }

    [Fact]
    public async Task FolderScan_WithNewMediaPlacement_And_WithoutSubfolders_ImportsCorrectly()
    {
        var mediaDir = Path.Combine(scanTestDirectory, "BackupFolder");
        Directory.CreateDirectory(mediaDir);
        File.WriteAllText(Path.Combine(mediaDir, "root_file.txt"), "root-data");

        var ignoredSubDir = Path.Combine(mediaDir, "IgnoredSubDir");
        Directory.CreateDirectory(ignoredSubDir);
        File.WriteAllText(Path.Combine(ignoredSubDir, "child.txt"), "child-data");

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
        options.AppStartCount = 10;
        appOptionsRepository.Save(AppOptionsDocument.DocumentId, options);

        using var viewModel = new MainWindowViewModel(repositoryManager);

        var scanner = new FolderCatalogScanner();
        var scanOptions = new FolderScanOptions(
            FolderPath: mediaDir,
            MediaName: "Custom Media Title",
            TargetParentId: null,
            RootType: CatalogDocumentType.Media,
            IncludeSubfolders: false,
            IncludeExtendedInfo: true);

        var scannedDocs = scanner.Scan(scanOptions);
        Assert.Equal(2, scannedDocs.Count); // Media root + root_file.txt

        await viewModel.AddImportedDocumentsAsync(scannedDocs);

        var rootDoc = scannedDocs[0];
        Assert.Equal("Custom Media Title", rootDoc.Name);
        Assert.Equal(CatalogDocumentType.Media, rootDoc.Type);
        Assert.Null(rootDoc.ParentId);

        using var reloadedVm = new MainWindowViewModel(repositoryManager);
        var rootMediaNode = reloadedVm.TreeNodes.FirstOrDefault(node => node.Title == "Custom Media Title");
        Assert.NotNull(rootMediaNode);

        reloadedVm.SelectedTreeNode = rootMediaNode;
        Assert.Single(reloadedVm.BrowserItems);
        Assert.Contains(reloadedVm.BrowserItems, item => item.Name == "root_file.txt");
        Assert.DoesNotContain(reloadedVm.BrowserItems, item => item.Name == "IgnoredSubDir");
    }
}

using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.Staging;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ArchiveMetadataFailureProgressTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    public void Dispose() => workspace.Dispose();

    [Fact]
    public async Task CollectAsync_ReportsFailedArchiveMemberAndPreservesSuccessfulMemberProperties()
    {
        var archivePath = Path.Combine(workspace.Root, "partial.zip");
        File.WriteAllBytes(archivePath, [1, 2, 3, 4]);
        var entry = new CatalogDocument
        {
            Id = "archive-1",
            Name = "partial.zip",
            ParentId = "library",
            Type = CatalogDocumentType.File,
            Size = new FileInfo(archivePath).Length,
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.FullName] = archivePath,
                ["LastWriteTime"] = File.GetLastWriteTimeUtc(archivePath).ToString("O")
            }
        };
        var media = new MediaExtensionManager([
            new MediaProvider("fixture.text", "1.0.0", new TextCapability())
        ]);
        var sequence = new IndexWorkItemSequence(media, [new ArchiveWorkItemProvider()]);
        var service = new MediaMetadataService(media, workItems: sequence);

        var outcome = await service.CollectAsync(entry, [entry]);

        Assert.Equal(MediaMetadataSkipReason.Failed, outcome.SkipReason);
        Assert.True(outcome.Stored);
        Assert.Contains("partial.zip", outcome.FailureReason);
        Assert.Contains("broken.txt", outcome.FailureReason);
        Assert.Contains("synthetic metadata failure", outcome.FailureReason);
        var readable = Assert.Single(outcome.Members, item => item.Name == "readable.txt");
        Assert.Contains("readable", readable.CatalogProperties.Values);
        var broken = Assert.Single(outcome.Members, item => item.Name == "broken.txt");
        Assert.DoesNotContain(broken.CatalogProperties.Values, value => value is string text && text == "readable");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task FolderScan_PublishesNavigableArchiveMembersAndPreservesContainerSize(
        bool includeTextProvider, bool publishStaged)
    {
        using var sandbox = new AppDataSandbox();
        var archivePath = Path.Combine(workspace.Root, "bundle.zip");
        using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "nested/red.txt", "nested/blue.txt", "unhandled.bin" })
            {
                using var output = zip.CreateEntry(name).Open();
                output.Write([1, 2, 3, 4]);
            }
        }

        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(provider.Resolve<RepositoryManager>());
        var media = new MediaExtensionManager(includeTextProvider
            ? [new MediaProvider("fixture.text", "1.0.0", new TextCapability())]
            : []);
        viewModel.RefreshMediaServices(media, indexWorkItems: new IndexWorkItemSequence(media, [new ZipWorkItemProvider()]));
        var scanner = new FolderCatalogScanner();
        var options = new FolderScanOptions(workspace.Root, TargetParentId: null);
        var documents = scanner.Scan(options);
        if (publishStaged)
        {
            using var staging = new InMemoryScanStagingStore();
            var session = staging.CreateSession();
            staging.StageDocuments(session.SessionId, documents);
            var result = await viewModel.PublishStagedScanAsync(staging, session.SessionId);
            Assert.Equal(6, result?.PublishedDocumentsCount);
            Assert.Null(staging.GetSession(session.SessionId));
        }
        else
        {
            await viewModel.AddImportedDocumentsAsync(documents);
        }

        var catalog = viewModel.GetAllCatalogEntries();
        var archive = Assert.Single(catalog, entry => entry.Name == "bundle.zip");
        var nested = Assert.Single(catalog, entry => entry.Name == "nested");
        var red = Assert.Single(catalog, entry => entry.Name == "red.txt");
        var blue = Assert.Single(catalog, entry => entry.Name == "blue.txt");
        var unhandled = Assert.Single(catalog, entry => entry.Name == "unhandled.bin");
        Assert.Equal(archive.Id, nested.ParentId);
        Assert.Equal(nested.Id, red.ParentId);
        Assert.Equal(nested.Id, blue.ParentId);
        Assert.Equal(archive.Id, unhandled.ParentId);
        Assert.Equal(CatalogDocumentType.Folder, nested.Type);
        Assert.Equal(CatalogDocumentType.File, archive.Type);
        Assert.Equal(2, archive.ChildrenCount);
        Assert.Equal(new FileInfo(archivePath).Length, archive.Size);
        Assert.Equal(8, nested.Size);
        Assert.False(red.Properties.ContainsKey(KnownPropertyKeys.FullName));
        Assert.Equal(includeTextProvider, red.Properties.ContainsKey("text"));
        Assert.Equal(includeTextProvider, blue.Properties.ContainsKey("text"));
        Assert.False(archive.Properties.ContainsKey("text"));

        var rootNode = Assert.Single(viewModel.TreeNodes);
        viewModel.SelectedTreeNode = rootNode;
        viewModel.SelectedBrowserItem = Assert.Single(viewModel.BrowserItems, entry => entry.Id == archive.Id);
        Assert.True(viewModel.NavigateToFolderCommand.CanExecute(null));
        viewModel.NavigateToFolderCommand.Execute(null);
        Assert.Equal(archive.Id, viewModel.SelectedTreeNode?.Key);
        Assert.Contains(viewModel.BrowserItems, entry => entry.Id == nested.Id);

        await viewModel.AddImportedDocumentsAsync(scanner.Scan(options));
        Assert.Equal(catalog.Select(entry => entry.Id).Order(), viewModel.GetAllCatalogEntries().Select(entry => entry.Id).Order());
    }

    private abstract class FixtureIndexer : IMetadataGatherer
    {
        public bool IsSupported(MetadataGatheringInput input) => input.IndexSource is not null;
        public string SourceId => GetType().Name;
        public string DisplayName => SourceId;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            input.IndexQueue!.Enqueue(await GetWorkItemsAsync(input.IndexSource!, cancellationToken));
            return MetadataGatheringResult.Success(SourceId);
        }

        protected abstract Task<IndexWorkItemSet> GetWorkItemsAsync(IndexWorkItemRequest request, CancellationToken cancellationToken);
    }

    private sealed class ZipWorkItemProvider : FixtureIndexer
    {
        protected override Task<IndexWorkItemSet> GetWorkItemsAsync(IndexWorkItemRequest request, CancellationToken cancellationToken)
        {
            if (request.SourcePath is not { } path || Path.GetExtension(path) != ".zip")
            {
                return Task.FromResult(IndexWorkItemSet.Empty);
            }

            var zip = ZipFile.OpenRead(path);
            var items = zip.Entries.Select(entry => new IndexWorkItem(
                entry.FullName, entry.Length, token => OpenMemberAsync(entry, token), entry.LastWriteTime)).ToArray();
            return Task.FromResult(new IndexWorkItemSet(items, () =>
            {
                zip.Dispose();
                return ValueTask.CompletedTask;
            }));
        }

        private static async Task<Stream> OpenMemberAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
        {
            using var source = entry.Open();
            var target = new MemoryStream();
            await source.CopyToAsync(target, cancellationToken);
            target.Position = 0;
            return target;
        }
    }

    private sealed class ArchiveWorkItemProvider : FixtureIndexer
    {
        protected override Task<IndexWorkItemSet> GetWorkItemsAsync(IndexWorkItemRequest request,
            CancellationToken cancellationToken) => Task.FromResult(new IndexWorkItemSet([
                new IndexWorkItem("readable.txt", 4,
                    _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4])), null),
                new IndexWorkItem("broken.txt", 7,
                    _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4, 5, 6, 7])), null)
            ], () => ValueTask.CompletedTask));
    }

    private sealed class TextCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput { get; } = new TestFileGathererOptions("fixture.text", 1) { Extensions = [".txt"] };

        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            var length = (long)properties["Length"];
            await input.Stream.ReadExactlyAsync(new byte[length], cancellationToken);
            if (length == 7)
            {
                throw new InvalidOperationException("synthetic metadata failure");
            }

            return Publish(properties, ("text", "readable"));
        }
    }
}

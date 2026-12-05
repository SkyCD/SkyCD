using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Couchbase.Repository;
using SkyCD.Couchbase.Repository;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Filter.AiContent.Contracts;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AiContentFilterImportTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();
    private readonly TestWorkspace workspace = new();

    public void Dispose()
    {
        sandbox.Dispose();
        workspace.Dispose();
    }

    [Fact]
    public async Task AddImportedDocumentsAsync_ConfiguredFilter_DropsExcludedFiles()
    {
        File.WriteAllText(Path.Combine(workspace.Root, "keep.txt"), "kept content");
        File.WriteAllText(Path.Combine(workspace.Root, "secret.txt"), "secret content");
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(provider.Resolve<RepositoryManager>());
        viewModel.RefreshContentFilterServices(new ContentFilterExtensionManager(
            [new NameMatchingFilter("secret")]));

        var parentId = viewModel.ResolveAddToListParentId(
            AddToListTargetPlacement.SelectedFolder, DropDestination.LibraryRootId);
        var scan = new FolderCatalogScanner().Scan(new FolderScanOptions(workspace.Root, TargetParentId: parentId));
        await viewModel.AddImportedDocumentsAsync(scan);

        var files = viewModel.GetAllCatalogEntries().Where(entry => entry.Type == CatalogDocumentType.File).ToArray();
        Assert.Contains(files, entry => entry.Name == "keep.txt");
        Assert.DoesNotContain(files, entry => entry.Name == "secret.txt");
    }

    [Fact]
    public async Task AddImportedDocumentsAsync_NoConfiguredFilter_KeepsEverything()
    {
        File.WriteAllText(Path.Combine(workspace.Root, "keep.txt"), "kept content");
        File.WriteAllText(Path.Combine(workspace.Root, "secret.txt"), "secret content");
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(provider.Resolve<RepositoryManager>());
        viewModel.RefreshContentFilterServices(new ContentFilterExtensionManager(
            [new NameMatchingFilter("secret", configured: false)]));

        var parentId = viewModel.ResolveAddToListParentId(
            AddToListTargetPlacement.SelectedFolder, DropDestination.LibraryRootId);
        var scan = new FolderCatalogScanner().Scan(new FolderScanOptions(workspace.Root, TargetParentId: parentId));
        await viewModel.AddImportedDocumentsAsync(scan);

        var files = viewModel.GetAllCatalogEntries().Where(entry => entry.Type == CatalogDocumentType.File).ToArray();
        Assert.Contains(files, entry => entry.Name == "keep.txt");
        Assert.Contains(files, entry => entry.Name == "secret.txt");
    }

    private sealed class NameMatchingFilter(string marker, bool configured = true) : IAiContentFilterCapability
    {
        public bool IsConfigured => configured;

        public Task<AiContentFilterResult> ShouldExcludeAsync(
            AiContentFilterQuery query,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(query);
            return Task.FromResult(query.FileName.Contains(marker, StringComparison.OrdinalIgnoreCase)
                ? AiContentFilterResult.Excluded("Excluded by the AI content filter.")
                : AiContentFilterResult.Included());
        }
    }
}

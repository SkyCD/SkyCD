using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CatalogSearchServiceTests
{
    [AvaloniaFact]
    public async Task UnrelatedPluginsCanSelectEntriesById()
    {
        using var sandbox = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", sandbox.Root);
        var repositories = new RepositoryManager(database);
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var documents = repositories.For<CatalogDocument>();
        var item = new CatalogDocument { Id = "search-target", Name = "Target.txt", Type = CatalogDocumentType.File };
        documents.Save(item.Id, item);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);

        foreach (var pluginId in new[] { "example.indexer", "example.reader" })
        {
            var service = host.ForPlugin(pluginId);
            Assert.False(await service.SelectItemAsync("missing"));
            Assert.True(await service.SelectItemAsync(item.Id));
            Assert.Equal(item.Id, viewModel.SelectedBrowserItem?.Id);
        }

    }
}

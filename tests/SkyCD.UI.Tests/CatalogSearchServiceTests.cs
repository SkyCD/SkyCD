using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog.Search;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CatalogSearchServiceTests
{
    [AvaloniaFact]
    public async Task UnrelatedPluginsCanOpenSearchSessionsAndRevealResults()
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
        item.Properties["token"] = "protected";
        documents.Save(item.Id, item);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception,
            () => new HashSet<string> { "token" });

        foreach (var pluginId in new[] { "example.indexer", "example.reader" })
        {
            var service = host.ForPlugin(pluginId);
            var session = Assert.IsAssignableFrom<ICatalogSearchSession>(await service.OpenSearchSessionAsync());
            var result = Assert.Single(await session.SearchAsync(Query(AdvancedCatalogField.Name, null, "Target.txt"), CancellationToken.None));
            Assert.Empty(await session.SearchAsync(Query(AdvancedCatalogField.CustomProperty, "token", "protected"), CancellationToken.None));
            session.Navigate(result.Id);
            Assert.Equal(item.Id, viewModel.SelectedBrowserItem?.Id);
        }

        static AdvancedCatalogQuery Query(AdvancedCatalogField field, string? key, string value) => new()
        {
            Root = new CatalogQueryGroup
            {
                Predicates = [new AdvancedCatalogPredicate { Field = field, Operator = AdvancedCatalogOperator.Equals, Key = key, Value = value }]
            }
        };
    }
}

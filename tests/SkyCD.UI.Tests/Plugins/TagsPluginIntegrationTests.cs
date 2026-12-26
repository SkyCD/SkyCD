using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using Avalonia.Headless.XUnit;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Tags;
using SkyCD.Plugin.Feature.Tags.Views;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Localization.AutomaticTranslation;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.Localization;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class TagsPluginIntegrationTests
{
    [AvaloniaFact]
    public async Task PluginPropertiesTabEditsAssignmentsAndDisabledHostKeepsThem()
    {
        using var workspace = new TestWorkspace();
        using var databases = new DatabaseManager();
        using var connection = databases.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databases);
        var items = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var properties = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        items.Save("entry", new CatalogDocument
        {
            Id = "entry", Name = "Entry", Type = CatalogDocumentType.File,
            Properties = new PropertiesCollection { ["skycd.catalog_tag_ids"] = new List<string> { "favorite" }, ["skycd.tags"] = "metadata" }
        });
        properties.Replace(new PropertiesCollection
        {
            ["skycd.tag_definitions"] = new List<object?>
            {
                new Dictionary<string, object?> { ["id"] = "favorite", ["name"] = "Favorite" },
                new Dictionary<string, object?> { ["id"] = "photos", ["name"] = "Photos" }
            }
        });
        using var vm = MainWindowViewModel.CreateForRepository(items);
        var state = new OpenCatalogState();
        using var host = new CatalogServiceHost(state, () => vm, (_, exception) => throw exception);
        vm.AttachOpenCatalogState(state, host);
        var catalogs = host.ForPlugin("skycd.tags");
        var plugin = new TagsPlugin(catalogs, new Text());
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        var contributions = new CatalogFeatureExtensionManager([plugin]);
        vm.RefreshCatalogFeatureServices(contributions);
        using var catalog = catalogs.Active;
        var item = catalog.Items.FindById("entry")!;
        var column = Assert.Single(contributions.GetDetailsColumns());
        Assert.Equal("Favorite", column.GetValue(item));
        Assert.True(column.BuildFilter(CatalogComparisonMethod.Equals, "Favorite").Compile()(item));
        var tab = Assert.Single(contributions.GetEntryDetailsTabs(item));
        using (var session = tab.CreateTab())
        {
            var view = Assert.IsType<TagSelectionView>(session.Content);
            var model = Assert.IsType<TagSelectionViewModel>(view.DataContext);
            Assert.True(model.Rows.Single(row => row.TagId == "favorite").IsAssigned);
            model.Rows.Single(row => row.TagId == "favorite").IsAssigned = false;
            model.Rows.Single(row => row.TagId == "photos").IsAssigned = true;
            await session.CommitAsync(CancellationToken.None);
        }
        vm.RefreshPluginMenuServices(new MenuExtensionManager([]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([]));
        items.InvalidateSnapshot();
        var saved = items.Get("entry")!;
        Assert.Equal("photos", Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(saved.Properties["skycd.catalog_tag_ids"])));
        Assert.Equal("metadata", saved.Properties["skycd.tags"]);
    }

    private sealed class Text : ITranslationService
    {
        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) { }
        public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators => [];
        public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Collections;
using SkyCD.Plugin.Feature.AdvancedSearch;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.Plugin.Feature.Collections.Models;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CollectionsPluginIntegrationTests
{
    [AvaloniaFact]
    public async Task EnabledPluginPersistsDefinitionsAndMissingPluginKeepsThem()
    {
        using var workspace = new TestWorkspace();
        using var databases = new DatabaseManager();
        using var connection = databases.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databases);
        var items = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var properties = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        items.Save("entry", new CatalogDocument { Id = "entry", Name = "Entry", Type = CatalogDocumentType.File });
        using var vm = MainWindowViewModel.CreateForRepository(items);
        var state = new OpenCatalogState();
        using var host = new CatalogServiceHost(state, () => vm, (_, exception) => throw exception);
        vm.AttachOpenCatalogState(state, host);
        var catalogs = host.ForPlugin("skycd.collections");
        var userInterface = new UserInterface();
        var plugin = new CollectionsPlugin(catalogs, userInterface, new Text(), new Provider(new SavedCatalogSearchCapability(catalogs, userInterface)));
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        var registration = Assert.Single(plugin.CatalogPropertyModels);
        CatalogPropertyModelRegistry.SetPluginModels([], plugin.CatalogPropertyModels);
        try
        {
            using (var catalog = catalogs.Active)
            {
                catalog.Properties[registration.Key] = new CollectionCatalogData
                {
                    Collections = [new CollectionDefinition("static", "Favorites", ["entry"]), new CollectionDefinition("query", "Search", [], "{\"version\":2}")]
                };
                await catalog.SaveAsync(CancellationToken.None);
            }
            var model = Assert.IsType<CollectionCatalogData>(properties.ReadProperties()[registration.Key]);
            Assert.Equal(2, model.Collections.Count);
            Assert.Equal("entry", Assert.Single(model.Collections[0].EntryIds));
            Assert.Equal("{\"version\":2}", model.Collections[1].SavedQueryJson);
            CatalogPropertyModelRegistry.SetPluginModels([], []);
            vm.RefreshPluginMenuServices(new MenuExtensionManager([]));
            using (var other = host.ForPlugin("skycd.other").Active)
            {
                other.Properties["unrelated"] = "value";
                await other.SaveAsync(CancellationToken.None);
            }
            CatalogPropertyModelRegistry.SetPluginModels([], plugin.CatalogPropertyModels);
            var restored = Assert.IsType<CollectionCatalogData>(properties.ReadProperties()[registration.Key]);
            Assert.Equal(model.Collections.Select(collection => collection.Id), restored.Collections.Select(collection => collection.Id));
            Assert.Equal(model.Collections[1].SavedQueryJson, restored.Collections[1].SavedQueryJson);
        }
        finally
        {
            CatalogPropertyModelRegistry.SetPluginModels([], []);
        }
    }

    private sealed class Provider(SavedCatalogSearchCapability capability) : IPluginServiceContainer
    {
        public TService? GetService<TService>() where TService : class => capability as TService;
    }

    private sealed class UserInterface : IUserInterfaceService
    {
        public IReadOnlyList<IDetailsColumn> AvailableDetailsColumns => [];
        public IReadOnlyDictionary<string, IPluginConfigurationPage> AvailableConfigurationPages => new Dictionary<string, IPluginConfigurationPage>();
        public IDisposable ShowStatusMessage(string text) => throw new NotSupportedException();
        public IStatusBarProgress ShowStatusProgressBar(double? maximum = null, string? text = null) => throw new NotSupportedException();
    }

    private sealed class Text : ITranslationService
    {
        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) { }
        public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators => [];
        public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

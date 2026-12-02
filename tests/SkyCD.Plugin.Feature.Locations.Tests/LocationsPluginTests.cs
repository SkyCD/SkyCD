using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using SkyCD.UI.Configuration;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocationsPluginTests
{
    [Fact]
    public void EnabledPluginContributesLocationColumnSearchFieldAndConfigurationPage()
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        stack.Api.SetEntryLocation("media", garage.Id);

        var plugin = stack.CreatePlugin();
        var features = new CatalogFeatureExtensionManager([plugin]);

        var column = Assert.Single(features.GetDetailsColumns());
        Assert.Equal("location", column.Key);
        Assert.Equal("Garage", column.SelectValue(Entry("file")));
        Assert.Null(column.SelectValue(Entry("unmapped")));

        var field = Assert.Single(features.GetAdvancedSearchFields());
        Assert.Equal("location", field.Key);
        Assert.True(field.Matches(Entry("file")));
        Assert.False(field.Matches(Entry("unmapped")));
        Assert.Equal("Garage", field.SelectValue?.Invoke(Entry("file")));

        Assert.IsNotAssignableFrom<IMenuPluginCapability>(plugin);
        var configuration = Assert.IsAssignableFrom<IPluginConfigurationCapability>(plugin);
        Assert.Equal("locations", Assert.Single(configuration.Configurations).ConfigurationId);
        Assert.NotEmpty(plugin.GetTranslations());
    }

    [Fact]
    public async Task CreateConfigurationPage_WithoutLocationApi_ThrowsInvalidOperation()
    {
        var plugin = new LocationsPlugin();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            plugin.CreatePageAsync(new PluginConfigurationRequest { ConfigurationId = "locations" }));
        Assert.Contains("host location API", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfigurationPageUsesTheTranslatedTitleAndEmbedsTheManagerView()
    {
        const string translationNamespace = "plugins.skycd.locations";
        using var stack = new Stack();
        var plugin = stack.CreatePlugin();
        LocalizationService.Current.Register(translationNamespace, plugin);
        try
        {
            Assert.Equal("Locations", Assert.Single(plugin.Configurations).Title);

            var page = await plugin.CreatePageAsync(new PluginConfigurationRequest { ConfigurationId = "locations" });
            var view = Assert.IsType<LocationsView>(page.Content);
            var viewModel = Assert.IsType<LocationsManagerViewModel>(view.DataContext);
            Assert.True(viewModel.IsCatalogOpen);
        }
        finally
        {
            LocalizationService.Current.Unregister(translationNamespace);
        }
    }

    [Fact]
    public async Task ConfigurationPageKeepsStoredSettingsOnAccept()
    {
        using var stack = new Stack();
        var plugin = stack.CreatePlugin();
        var page = await plugin.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = "locations",
            CurrentSettings = new Dictionary<string, string?> { ["kept"] = "value" }
        });

        var result = await page.AcceptAsync();

        Assert.True(result.Success);
        Assert.Equal("value", result.Settings["kept"]);
    }

    [Fact]
    public async Task AcceptConfigurationPage_PersistsPendingLocation()
    {
        using var stack = new Stack();
        var plugin = stack.CreatePlugin();
        var request = new PluginConfigurationRequest { ConfigurationId = "locations" };
        using var page = await plugin.CreatePageAsync(request);
        var manager = Assert.IsType<LocationsManagerViewModel>(Assert.IsType<LocationsView>(page.Content).DataContext);
        Assert.Null(manager.SaveLocation(null, "  QA Shelf A  ", null));
        Assert.Empty(stack.Api.GetLocations());

        Assert.True((await page.AcceptAsync()).Success);
        Assert.Empty(stack.Api.GetLocations());
        Assert.Null(Assert.IsType<LocationsView>(page.Content).CommitPreparedSettings());

        using var reopened = await plugin.CreatePageAsync(request);
        var reopenedManager = Assert.IsType<LocationsManagerViewModel>(
            Assert.IsType<LocationsView>(reopened.Content).DataContext);
        Assert.Equal("QA Shelf A", Assert.Single(reopenedManager.Locations).Name);
        Assert.Equal("QA Shelf A", Assert.Single(stack.Api.GetLocations()).Name);
    }

    [Theory]
    [InlineData('A', 300)]
    [InlineData('\u754C', 100)]
    public void SaveLocation_PersistsFullLongNameWithABoundedId(char character, int length)
    {
        using var stack = new Stack();
        var manager = new LocationsManagerViewModel(stack.Api);
        var name = new string(character, length);
        Assert.Null(manager.SaveLocation(null, name, null));

        var stored = Assert.Single(stack.Api.GetLocations());
        Assert.Equal(name, stored.Name);
        Assert.InRange(Encoding.UTF8.GetByteCount(stored.Id), 1, 240);

        var other = stack.Api.CreateLocation(name + "!");
        Assert.NotEqual(stored.Id, other.Id);
        stack.Api.SetEntryLocation("media", stored.Id);
        Assert.Equal(name, stack.Api.GetEffectiveLocationName("file"));
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("Garage")]
    public async Task LocationEditorRejectsInvalidNameAndAllowsRetry(string name)
    {
        using var stack = new Stack();
        stack.Api.CreateLocation("Garage");
        using var page = await stack.CreatePlugin().CreatePageAsync(
            new PluginConfigurationRequest { ConfigurationId = "locations" });
        var view = Assert.IsType<LocationsView>(page.Content);
        var manager = Assert.IsType<LocationsManagerViewModel>(view.DataContext);

        Assert.False(string.IsNullOrWhiteSpace(manager.SaveLocation(null, name, null)));
        Assert.Equal("Garage", Assert.Single(manager.Locations).Name);
        Assert.Null(manager.SaveLocation(null, "Shelf B", null));

        Assert.True((await page.AcceptAsync()).Success);
        Assert.Single(stack.Api.GetLocations());
        Assert.Null(view.CommitPreparedSettings());
        Assert.Contains(stack.Api.GetLocations(), row => row.Name == "Shelf B");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptionsPageStagesLocationEditsAndAssignmentsUntilSave(bool save)
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        var shed = stack.Api.CreateLocation("Shed");
        var obsolete = stack.Api.CreateLocation("Obsolete");
        stack.Api.SetEntryLocation("media", garage.Id);
        stack.Api.SetEntryLocation("folder", obsolete.Id);

        var plugin = stack.CreatePlugin();
        var request = new PluginConfigurationRequest { ConfigurationId = "locations" };
        using (var page = await plugin.CreatePageAsync(request))
        {
            var view = Assert.IsType<LocationsView>(page.Content);
            var manager = Assert.IsType<LocationsManagerViewModel>(view.DataContext);
            var geography = new LocationGeography("Vilnius, Lithuania", 54.6872, 25.2797);
            Assert.Null(manager.SaveLocation(null, "Attic", geography));
            var target = manager.Locations.Single(row => row.Name == "Attic");
            manager.ConfirmMergeLocations(manager.Locations.Single(row => row.Id == garage.Id), target);
            Assert.Equal(geography, manager.GetGeography(manager.SelectedLocation));
            var renamed = manager.Locations.Single(row => row.Id == shed.Id);
            Assert.Null(manager.SaveLocation(renamed, "Workshop", new LocationGeography("Kaunas", null, null)));
            manager.SelectedLocation = manager.Locations.Single(row => row.Id == obsolete.Id);
            manager.DeleteLocationCommand.Execute(null);

            Assert.Equal(["Attic", "Workshop"], manager.Locations.Select(row => row.Name));
            Assert.Equal(["Garage", "Obsolete", "Shed"], stack.Api.GetLocations().Select(row => row.Name));
            Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("media"));
            Assert.Equal("Obsolete", stack.Api.GetEffectiveLocationName("file"));

            if (save)
            {
                Assert.True((await page.AcceptAsync()).Success);
                Assert.Equal(["Garage", "Obsolete", "Shed"], stack.Api.GetLocations().Select(row => row.Name));
                Assert.Null(view.CommitPreparedSettings());
            }
        }

        using var reopened = await plugin.CreatePageAsync(request);
        var reopenedManager = Assert.IsType<LocationsManagerViewModel>(
            Assert.IsType<LocationsView>(reopened.Content).DataContext);
        if (save)
        {
            Assert.Equal(["Attic", "Workshop"], reopenedManager.Locations.Select(row => row.Name));
            Assert.Equal("Attic", stack.Api.GetEffectiveLocationName("media"));
            Assert.Equal("Attic", stack.Api.GetEffectiveLocationName("file"));
            Assert.Equal(3, reopenedManager.Locations.Single(row => row.Name == "Attic").UsageCount);
            Assert.Equal(new LocationGeography("Vilnius, Lithuania", 54.6872, 25.2797),
                reopenedManager.GetGeography(reopenedManager.Locations.Single(row => row.Name == "Attic")));
            Assert.Equal(new LocationGeography("Kaunas", null, null), stack.Api.GetGeography(shed.Id));
        }
        else
        {
            Assert.Equal(["Garage", "Obsolete", "Shed"], reopenedManager.Locations.Select(row => row.Name));
            Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("media"));
            Assert.Equal("Obsolete", stack.Api.GetEffectiveLocationName("file"));
            Assert.Null(stack.Api.GetGeography(shed.Id));
        }
    }

    [Fact]
    public async Task FailedDeferredLocationEditRollsBackEarlierEdits()
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        var shed = stack.Api.CreateLocation("Shed");
        stack.Api.SetEntryLocation("media", garage.Id);
        using var page = await stack.CreatePlugin().CreatePageAsync(
            new PluginConfigurationRequest { ConfigurationId = "locations" });
        var view = Assert.IsType<LocationsView>(page.Content);
        var manager = Assert.IsType<LocationsManagerViewModel>(view.DataContext);
        manager.ConfirmMergeLocations(manager.Locations.Single(row => row.Id == garage.Id),
            manager.Locations.Single(row => row.Id == shed.Id));
        Assert.Null(manager.SaveLocation(null, "Attic", null));
        Assert.True((await page.AcceptAsync()).Success);

        stack.Api.CreateLocation("Attic");

        Assert.False(string.IsNullOrEmpty(view.CommitPreparedSettings()));
        Assert.True(manager.HasError);
        Assert.Equal(["Attic", "Garage", "Shed"], stack.Api.GetLocations().Select(row => row.Name));
        Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("media"));
    }

    [Fact]
    public void InheritanceResolvesAncestorLocationForColumnAndSearch()
    {
        using var stack = new Stack();
        var plugin = stack.CreatePlugin();
        var features = new CatalogFeatureExtensionManager([plugin]);
        var column = Assert.Single(features.GetDetailsColumns());

        var garage = stack.Api.CreateLocation("Garage");
        stack.Api.SetEntryLocation("media", garage.Id);

        Assert.Equal("Garage", column.SelectValue(Entry("folder")));
        Assert.Equal("Garage", column.SelectValue(Entry("file")));
        Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("media"));
        Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("file"));
    }

    [Fact]
    public void MergeMovesAssignmentsAndDeleteClearsThem()
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        var attic = stack.Api.CreateLocation("Attic");
        stack.Api.SetEntryLocation("media", garage.Id);
        stack.Api.SetEntryLocation("file", attic.Id);

        stack.Api.MergeLocations(attic.Id, garage.Id);

        var remaining = Assert.Single(stack.Api.GetLocations());
        Assert.Equal(garage.Id, remaining.Id);
        Assert.Equal(3, remaining.UsageCount);
        Assert.Equal("Garage", stack.Api.GetEffectiveLocationName("file"));

        stack.Api.DeleteLocation(garage.Id);

        Assert.Empty(stack.Api.GetLocations());
        Assert.Null(stack.Api.GetEffectiveLocationName("file"));
        Assert.False(stack.Documents.Get("file")!.Properties.ContainsKey("LocationId"));
    }

    [Fact]
    public void DisabledPluginLeavesLocationDataIntact()
    {
        using var workspace = new TestWorkspace();
        string locationName;
        using (var database = OpenDatabase(workspace.Root))
        {
            var documents = OpenDocuments(database);
            var state = new OpenCatalogState();
            state.Attach(documents);
            using var api = new LocationApiAdapter(state);
            var garage = api.CreateLocation("Garage");
            api.SetEntryLocation("media", garage.Id);
            locationName = garage.Name;

            var features = new CatalogFeatureExtensionManager([]);
            Assert.Empty(features.GetDetailsColumns());
            Assert.Empty(features.GetAdvancedSearchFields());
        }

        using (var database = OpenDatabase(workspace.Root))
        {
            var state = new OpenCatalogState();
            state.Attach(OpenDocuments(database));
            using var api = new LocationApiAdapter(state);
            var location = Assert.Single(api.GetLocations());
            Assert.Equal(locationName, location.Name);
            Assert.Equal("Garage", api.GetEffectiveLocationName("file"));
        }
    }

    [Fact]
    public void LocationsManager_CreatesEditsMergesAndDeletes()
    {
        const string translationNamespace = "plugins.skycd.locations";
        LocalizationService.Current.Register(translationNamespace, new LocationsPlugin());
        try
        {
            using var stack = new Stack();
            var viewModel = new LocationsManagerViewModel(stack.Api);

            Assert.Null(viewModel.SaveLocation(null, "  Garage  ", null));
            var garage = Assert.Single(viewModel.Locations);
            Assert.Null(stack.Api.GetGeography(garage.Id));

            var geography = new LocationGeography("10 Main Street", 0, 0);
            Assert.Null(viewModel.SaveLocation(garage, "Shelf A", geography));
            var shelf = Assert.Single(viewModel.Locations);
            Assert.Equal(garage.Id, shelf.Id);
            Assert.Equal("Shelf A", shelf.Name);
            Assert.Equal(geography, viewModel.GetGeography(shelf));

            Assert.Null(viewModel.SaveLocation(shelf, "Shelf A", null));
            Assert.Null(stack.Api.GetGeography(shelf.Id));
            Assert.Null(viewModel.SaveLocation(null, "Attic", null));

            var source = viewModel.Locations.Single(location => location.Name == "Attic");
            var target = viewModel.Locations.Single(location => location.Name == "Shelf A");
            viewModel.SelectedLocation = source;
            viewModel.ConfirmMergeLocations(source, target);
            Assert.Single(stack.Api.GetLocations());
            Assert.Contains("Attic", viewModel.StatusText);

            // Deleting keeps the in-use warning message.
            var garageWithUsage = stack.Api.CreateLocation("Garage");
            stack.Api.SetEntryLocation("media", garageWithUsage.Id);
            var deleteViewModel = new LocationsManagerViewModel(stack.Api);
            deleteViewModel.SelectedLocation =
                deleteViewModel.Locations.Single(location => location.Id == garageWithUsage.Id);
            var usageCount = deleteViewModel.SelectedLocation!.UsageCount;
            Assert.True(usageCount > 0);
            deleteViewModel.DeleteLocationCommand.Execute(null);
            Assert.Contains(usageCount.ToString(), deleteViewModel.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            LocalizationService.Current.Unregister(translationNamespace);
        }
    }

    [Fact]
    public void MergeUsesUpdatedSourceNameAndMovesAssignments()
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        var attic = stack.Api.CreateLocation("Attic");
        stack.Api.SetEntryLocation("media", garage.Id);
        var viewModel = new LocationsManagerViewModel(stack.Api);
        var original = Assert.Single(viewModel.Locations, location => location.Id == garage.Id);
        Assert.Null(viewModel.SaveLocation(original, "Garage North", null));

        var source = Assert.IsType<LocationRow>(viewModel.SelectedLocation);
        var dialog = new MergeLocationsDialogViewModel(source, viewModel.GetMergeDestinations(source));
        Assert.Equal("Garage North", dialog.SourceName);
        Assert.NotSame(original, source);
        var destination = Assert.Single(dialog.Destinations);
        Assert.Equal(attic.Id, destination.Id);

        viewModel.ConfirmMergeLocations(source, destination);

        Assert.Equal(attic.Id, Assert.Single(stack.Api.GetLocations()).Id);
        Assert.Equal("Attic", stack.Api.GetEffectiveLocationName("media"));
        Assert.Equal(attic.Id, viewModel.SelectedLocation?.Id);
    }

    [Fact]
    public void ManagerReportsCatalogUnavailableWithoutAnOpenCatalog()
    {
        var state = new OpenCatalogState();
        using var api = new LocationApiAdapter(state);
        var viewModel = new LocationsManagerViewModel(api);

        Assert.False(viewModel.IsCatalogOpen);
        Assert.True(viewModel.ShowCatalogUnavailable);
        Assert.Empty(viewModel.Locations);
        Assert.False(viewModel.AddLocationCommand.CanExecute(null));
        Assert.False(viewModel.DeleteLocationCommand.CanExecute(null));
        Assert.False(viewModel.MergeLocationsCommand.CanExecute(null));
    }

    [Fact]
    public void MergeLocationsDialog_RequiresADestinationAndExposesTheSourceSummary()
    {
        const string translationNamespace = "plugins.skycd.locations";
        LocalizationService.Current.Register(translationNamespace, new LocationsPlugin());
        try
        {
            var source = new LocationRow("source", "Garage", 3);
            var destinations = new[]
            {
                new LocationRow("attic", "Attic", 0),
                new LocationRow("shelf", "Shelf", 0)
            };
            var dialog = new MergeLocationsDialogViewModel(source, destinations);

            Assert.Equal("Garage", dialog.SourceName);
            Assert.Equal(3, dialog.UsageCount);
            Assert.Equal(2, dialog.Destinations.Count);
            Assert.Null(dialog.SelectedDestination);
            Assert.False(dialog.CanConfirm);

            dialog.SelectedDestination = destinations[1];
            Assert.True(dialog.CanConfirm);

            dialog.SelectedDestination = null;
            Assert.False(dialog.CanConfirm);
        }
        finally
        {
            LocalizationService.Current.Unregister(translationNamespace);
        }
    }

    [Fact]
    public void RequestingTheEditorDoesNotChangeTheListOrCatalog()
    {
        using var stack = new Stack();
        var garage = stack.Api.CreateLocation("Garage");
        var manager = new LocationsManagerViewModel(stack.Api);
        var row = Assert.Single(manager.Locations);
        var requests = new List<LocationRow?>();
        manager.LocationEditorRequested += requests.Add;

        manager.AddLocationCommand.Execute(null);
        manager.EditLocationCommand.Execute(null);

        Assert.Equal(new LocationRow?[] { null, row }, requests);
        Assert.Same(row, Assert.Single(manager.Locations));
        Assert.Equal(garage, Assert.Single(stack.Api.GetLocations()));
    }

    [Fact]
    public void PluginWithoutLocationApiKeepsContributionsInert()
    {
        var plugin = new LocationsPlugin();
        var features = new CatalogFeatureExtensionManager([plugin]);

        var column = Assert.Single(features.GetDetailsColumns());
        Assert.Null(column.SelectValue(Entry("file")));
        var field = Assert.Single(features.GetAdvancedSearchFields());
        Assert.False(field.Matches(Entry("file")));
        Assert.NotEmpty(plugin.GetTranslations()["en"]);
    }

    private static CatalogEntry Entry(string id) =>
        new(id, id, id, null, CatalogEntryKind.File, 0, new Dictionary<string, string>());

    private static Database OpenDatabase(string directory) =>
        new("locations-plugin", new DatabaseConfiguration { Directory = directory });

    private static CatalogDocumentRepository OpenDocuments(Database database)
    {
        var collection = database.GetDefaultCollection();
        var documents = new CatalogDocumentRepository();
        documents.Initialize(typeof(CatalogDocument), collection.Name, collection);
        var existing = documents.Get("media");
        if (existing is null)
        {
            documents.Save("media", Document("media", null, CatalogDocumentType.Media));
            documents.Save("folder", Document("folder", "media", CatalogDocumentType.Folder));
            documents.Save("file", Document("file", "folder", CatalogDocumentType.File));
        }

        return documents;
    }

    private static CatalogDocument Document(string id, string? parentId, CatalogDocumentType type) =>
        new()
        {
            Id = id,
            Name = id,
            ParentId = parentId,
            Type = type,
            Size = 0,
            Properties = new PropertiesCollection()
        };

    private sealed class Stack : IDisposable
    {
        private readonly TestWorkspace workspace = new();
        private readonly Database database;
        private readonly OpenCatalogState state = new();

        public Stack()
        {
            database = OpenDatabase(workspace.Root);
            Documents = OpenDocuments(database);
            state.Attach(Documents);
            state.Path = "test-catalog";
            Api = new LocationApiAdapter(state);
        }

        public CatalogDocumentRepository Documents { get; }

        public LocationApiAdapter Api { get; }

        public LocationsPlugin CreatePlugin()
        {
            var plugin = new LocationsPlugin();
            plugin.InitializeLocationApi(Api);
            return plugin;
        }

        public void Dispose()
        {
            Api.Dispose();
            state.Attach(null);
            database.Dispose();
            workspace.Dispose();
        }
    }
}

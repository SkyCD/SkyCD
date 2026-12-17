using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public class FeatureContextMenuTests
{
    [Fact]
    public void EntryCommandsAlreadyInAMenuGroup_AreNotRepeatedInTheContextMenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands:
            [
                new EntryCommandContribution("demo.first", "First", 10),
                new EntryCommandContribution("demo.second", "Second", 20)
            ],
            menus:
            [
                new MenuContribution("demo.first", "First", "Demo", 10),
                new MenuContribution("demo.second", "Second", "Demo", 20),
                new MenuContribution("demo.contacts", "Contacts", "Demo", 30)
            ]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var group = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "feature_Demo");

        Assert.Equal(["First", "Second", "Contacts"], group.Items.Select(item => item.Header));
        Assert.DoesNotContain(vm.BrowserContextMenuItems, item => item.Key == "demo.first");
    }

    [Fact]
    public async Task FeatureMenu_RunsRegisteredEntryCommandFromItsOwner()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [new EntryCommandContribution("demo.open", "Open", 10) { AppliesTo = _ => true }],
            menus: [new MenuContribution("demo.open", "Open", "Demo", 10)]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var group = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "feature_Demo");
        var command = Assert.Single(group.Items);
        Assert.True(command.IsEnabled);

        await vm.ExecutePluginMenuCommandAsync(command.Key!);

        Assert.Equal(1, plugin.EntryExecutions);
        Assert.Equal(0, plugin.MenuExecutions);
    }

    [Fact]
    public void EntryCommandsWithoutAMenuGroup_AppearDirectlyInTheContextMenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [new EntryCommandContribution("demo.first", "First", 10)],
            menus: []);
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var item = Assert.Single(vm.BrowserContextMenuItems, entry => entry.Key == "demo.first");

        Assert.Equal("First", item.Header);
        Assert.DoesNotContain(vm.BrowserContextMenuItems, entry => entry.Key != null && entry.Key.StartsWith("feature_"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ContextMenus_NeverShowConsecutiveOrEdgeSeparators(bool hasMenuGroup, bool hasEntryCommand)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: hasEntryCommand ? [new EntryCommandContribution("demo.action", "Action", 10)] : [],
            menus: hasMenuGroup ? [new MenuContribution("demo.contacts", "Contacts", "Demo", 10)] : []);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        AssertSeparatorPlacement(vm.BrowserContextMenuItems);
        AssertSeparatorPlacement(vm.TreeContextMenuItems);
    }

    [Fact]
    public void MenuGroup_IsPrecededByExactlyOneSeparator()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [],
            menus: [new MenuContribution("demo.contacts", "Contacts", "Demo", 10)]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        foreach (var items in new[] { vm.BrowserContextMenuItems, vm.TreeContextMenuItems })
        {
            var index = items.ToList().FindIndex(item => item.Key == "feature_Demo");
            Assert.True(index > 1);
            Assert.Equal("-", items[index - 1].Header);
            Assert.NotEqual("-", items[index - 2].Header);
        }
    }

    [Fact]
    public void ContextMenuContributions_RenderDirectItemsAndSubmenusInBrowserAndTree()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [],
            menus: [],
            contextMenus:
            [
                new ContextMenuContribution("demo.direct", "Direct", 10),
                new ContextMenuContribution("demo.locate", "Open in Locations", 20, "Locations")
            ]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        foreach (var items in new[] { vm.BrowserContextMenuItems, vm.TreeContextMenuItems })
        {
            AssertSeparatorPlacement(items);
            var direct = Assert.Single(items, item => item.Key == "demo.direct");
            Assert.Equal("Direct", direct.Header);
            Assert.True(direct.IsEnabled);
            var group = Assert.Single(items, item => item.Key == "feature_Locations");
            Assert.Equal("Locations", group.Header);
            Assert.Equal("Open in Locations", Assert.Single(group.Items).Header);
        }
    }

    [Fact]
    public void ContextMenuContributions_WithLegacyLocationGroup_ShareOneSubmenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [],
            menus: [new MenuContribution("demo.legacy", "Legacy", "Locations", 5)],
            contextMenus: [new ContextMenuContribution("demo.current", "Current", 10, "Locations")]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var group = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "feature_Locations");

        Assert.Equal(["Legacy", "Current"], group.Items.Select(item => item.Header));
    }

    [Fact]
    public async Task ContextMenuContribution_HonorsAvailabilityAndExecutesFromContextMenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var allowed = false;
        var plugin = new FakeFeaturePlugin(
            commands: [],
            menus: [],
            contextMenus:
            [
                new ContextMenuContribution("demo.locate", "Open in Locations", 10, "Locations")
                {
                    CanExecute = _ => allowed
                }
            ]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        Assert.False(vm.BrowserContextMenuItems
            .Single(item => item.Key == "feature_Locations").Items.Single().IsEnabled);
        await vm.ExecutePluginMenuCommandAsync("demo.locate", fromContextMenu: true);
        Assert.Equal(0, plugin.MenuExecutions);

        allowed = true;
        vm.RefreshTopMenuState();
        Assert.True(vm.BrowserContextMenuItems
            .Single(item => item.Key == "feature_Locations").Items.Single().IsEnabled);

        await vm.ExecutePluginMenuCommandAsync("demo.locate", fromContextMenu: true);

        Assert.Equal(1, plugin.MenuExecutions);
        Assert.Equal("demo.locate", plugin.LastMenuCommandId);
    }

    [Fact]
    public void EntryCommandForContextMenuContribution_IsNotRepeatedInTheContextMenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            commands: [new EntryCommandContribution("demo.direct", "Direct", 10)],
            menus: [],
            contextMenus: [new ContextMenuContribution("demo.direct", "Direct", 10)]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var item = Assert.Single(vm.BrowserContextMenuItems, entry => entry.Key == "demo.direct");

        Assert.Equal("Direct", item.Header);
    }

    private static void AssertSeparatorPlacement(IReadOnlyList<MainMenuItemViewModel> items)
    {
        Assert.NotEmpty(items);
        Assert.NotEqual("-", items[0].Header);
        Assert.NotEqual("-", items[^1].Header);
        for (var i = 1; i < items.Count; i++)
        {
            Assert.False(items[i - 1].Header == "-" && items[i].Header == "-",
                $"Two consecutive separators at index {i - 1}.");
        }
    }

    private static void SelectFirstBrowserItem(MainWindowViewModel vm)
    {
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedBrowserItem = vm.BrowserItems.First();
    }

    private sealed class FakeFeaturePlugin(
        IReadOnlyList<EntryCommandContribution> commands,
        IReadOnlyCollection<MenuContribution> menus,
        IReadOnlyCollection<ContextMenuContribution>? contextMenus = null)
        : ICatalogFeaturePluginCapability, IMenuPluginCapability
    {
        public event EventHandler? DataChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogRecord> entries) => [];

        public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() => [];

        public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields() => [];

        public IReadOnlyList<EntryCommandContribution> GetEntryCommands() => commands;
        public int EntryExecutions { get; private set; }
        public int MenuExecutions { get; private set; }
        public string? LastMenuCommandId { get; private set; }

        public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogRecord entry,
            CancellationToken cancellationToken = default)
        {
            EntryExecutions++;
            return Task.FromResult(true);
        }

        public IReadOnlyCollection<MenuContribution> GetMenuContributions() => menus;

        public IReadOnlyCollection<ContextMenuContribution> GetContextMenuContributions() =>
            contextMenus ?? [];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            MenuExecutions++;
            LastMenuCommandId = commandId;
            return Task.CompletedTask;
        }
    }
}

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
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public class FeatureContextMenuTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ContextMenus_NeverShowConsecutiveOrEdgeSeparators(bool hasMenuGroup, bool hasContextCommand)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            menus: hasMenuGroup ? [new MenuContribution("demo.contacts", "Contacts", "Demo", 10)] : [],
            contextMenus: hasContextCommand ? [new MenuContribution("demo.action", "Action", Order: 10)] : []);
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
            menus: [],
            contextMenus:
            [
                new MenuContribution("demo.direct", "Direct", Order: 10),
                new MenuContribution("demo.locate", "Open in Locations", "Locations", 20)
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
            menus: [new MenuContribution("demo.legacy", "Legacy", "Locations", 5)],
            contextMenus: [new MenuContribution("demo.current", "Current", "Locations", 10)]);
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
            menus: [],
            contextMenus:
            [
                new MenuContribution("demo.locate", "Open in Locations", "Locations", 10)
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
    public async Task ContextMenuCommandReceivesSelectionFromActivePane()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin([], [new MenuContribution("demo.selection", "Selection")]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        vm.ActivePane = ActivePane.Browser;
        var selected = vm.BrowserItems.Take(2).ToList();
        vm.SelectedBrowserItems = selected;
        var expected = selected.Select(item => item.Id).ToArray();
        Assert.Equal(2, expected.Length);
        await vm.ExecutePluginMenuCommandAsync("demo.selection", fromContextMenu: true);
        Assert.Equal(expected, plugin.LastSelection.Select(item => item.Id));

        vm.ActivePane = ActivePane.Tree;
        await vm.ExecutePluginMenuCommandAsync("demo.selection", fromContextMenu: true);
        Assert.Equal(vm.SelectedTreeNode!.Key, Assert.Single(plugin.LastSelection).Id);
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
        IReadOnlyCollection<MenuContribution> menus,
        IReadOnlyCollection<MenuContribution>? contextMenus = null)
        : ICatalogFeaturePluginCapability, IMenuPluginCapability
    {
        public event EventHandler? DataChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogItem> entries) => [];

        public IReadOnlyList<DetailsColumnContribution> DetailsColumns => [];

        public IReadOnlyList<AdvancedSearchFieldContribution> AdvancedSearchFields => [];

        public int MenuExecutions { get; private set; }
        public string? LastMenuCommandId { get; private set; }
        public IReadOnlyList<CatalogItem> LastSelection { get; private set; } = [];

        public IReadOnlyCollection<MenuContribution> MenuContributions => menus;

        public IReadOnlyCollection<MenuContribution> ContextMenuContributions =>
            contextMenus ?? [];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            MenuExecutions++;
            LastMenuCommandId = commandId;
            LastSelection = context.Selection;
            return Task.CompletedTask;
        }
    }
}

using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using SkyCD.SDK.UI.Menu;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using Xunit;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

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
            menus: [],
            contextMenus: (hasMenuGroup ? new TestMenuItem[] { new("demo.group", "Demo", Order: 10) { Submenus = [new TestMenuItem("demo.contacts", "Contacts")] } } : [])
                .Concat(hasContextCommand ? [new TestMenuItem("demo.action", "Action", Order: 10)] : []).ToArray());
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
            menus: [], contextMenus: [new TestMenuItem("demo.group", "Demo", Order: 10) { Submenus = [new TestMenuItem("demo.contacts", "Contacts")] }]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        foreach (var items in new[] { vm.BrowserContextMenuItems, vm.TreeContextMenuItems })
        {
            var index = items.ToList().FindIndex(item => item.Key == "demo.group");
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
                new TestMenuItem("demo.direct", "Direct", Order: 10),
                new TestMenuItem("demo.locations", "Locations", Order: 20) { Submenus = [new TestMenuItem("demo.locate", "Open in Locations")] }
            ]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        foreach (var items in new[] { vm.BrowserContextMenuItems, vm.TreeContextMenuItems })
        {
            AssertSeparatorPlacement(items);
            var direct = Assert.Single(items, item => item.Key == "demo.direct");
            Assert.Equal("Direct", direct.Header);
            Assert.True(direct.IsEnabled);
            var group = Assert.Single(items, item => item.Key == "demo.locations");
            Assert.Equal("Locations", group.Header);
            Assert.Equal("Open in Locations", Assert.Single(group.Items).Header);
        }
    }

    [Fact]
    public void ContextMenuContributions_AttachToExistingSubmenu()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin(
            menus: [],
            contextMenus: [new TestMenuItem("demo.locations", "Locations", Order: 5) { Submenus = [new TestMenuItem("demo.legacy", "Legacy")] }, new TestMenuItem("demo.current", "Current", "demo.locations", 10)]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        var group = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "demo.locations");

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
                new TestMenuItem("demo.locations", "Locations", Order: 10)
                { Submenus = [new TestMenuItem("demo.locate", "Open in Locations") { Enabled = (_, _) => Task.FromResult(allowed) }] }
            ]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        SelectFirstBrowserItem(vm);

        Assert.False(vm.BrowserContextMenuItems
            .Single(item => item.Key == "demo.locations").Items.Single().IsEnabled);
        await vm.ExecutePluginMenuCommandAsync("demo.locate", fromContextMenu: true);
        Assert.Equal(0, plugin.MenuExecutions);

        allowed = true;
        vm.RefreshTopMenuState();
        Assert.True(vm.BrowserContextMenuItems
            .Single(item => item.Key == "demo.locations").Items.Single().IsEnabled);

        await vm.ExecutePluginMenuCommandAsync("demo.locate", fromContextMenu: true);

        Assert.Equal(1, plugin.MenuExecutions);
        Assert.Equal("demo.locate", plugin.LastMenuCommandId);
    }

    [Fact]
    public async Task ContextMenuCommandReceivesSelectionFromActivePane()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeFeaturePlugin([], [new TestMenuItem("demo.selection", "Selection")]);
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

    [Fact]
    public async Task MenuItems_RenderIconsAndToggleStateAndUpdateVisibility()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var toggle = new ToggleFixture();
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new TogglePlugin(toggle)]));
        await vm.RefreshPluginMenuStateAsync();
        var item = Assert.Single(vm.ToolsMenuItems, item => item.Key == toggle.CommandId);
        Assert.Equal(Avalonia.Controls.MenuItemToggleType.CheckBox, item.ToggleType);
        Assert.Same(toggle.Icon, item.Icon);
        Assert.False(item.IsChecked);

        await vm.ExecutePluginMenuCommandAsync(toggle.CommandId);
        Assert.True(item.IsChecked);
        toggle.Show = false;
        await vm.RefreshPluginMenuStateAsync();
        Assert.False(item.IsVisible);
        Assert.False(item.IsEnabled);
        Assert.False(vm.ToolsMenuItems.Last(separator => separator.Header == "-").IsVisible);
        await vm.ExecutePluginMenuCommandAsync(toggle.CommandId);
        Assert.True(toggle.IsActivated);
    }

    private sealed class TogglePlugin(ToggleFixture item) : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [item];
    }

    private sealed class ToggleFixture : IPositionedMenuItem, IToggleableMenuItem
    {
        public string CommandId => "demo.toggle";
        public string Title => "Toggle";
        public string Location => "Tools";
        public byte[] Icon { get; } = [1];
        public bool SeparatorBefore => true;
        public bool Show { get; set; } = true;
        public bool IsActivated { get; private set; }
        public Task<bool> IsVisibleAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selection) => Task.FromResult(Show);
        public Task ExecuteAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selection, CancellationToken token = default)
        {
            IsActivated = !IsActivated;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void LocalizationRefreshRediscoversPluginSubmenuTitles()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var title = "Actions";
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new LocalizedPlugin(() => title)]));
        Assert.Equal("Actions", Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "demo.localized").Header);
        title = "Veiksmai";
        vm.RefreshLocalization();
        Assert.Equal("Veiksmai", Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "demo.localized").Header);
    }

    private sealed class LocalizedPlugin(Func<string> title) : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];
        public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions =>
            [new TestMenuItem("demo.localized", title()) { Submenus = [new TestMenuItem("demo.action", "Action")] }];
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
        IReadOnlyCollection<TestMenuItem> menus,
        IReadOnlyCollection<TestMenuItem>? contextMenus = null)
        : IMenuPluginCapability
    {

        public int MenuExecutions { get; private set; }
        public string? LastMenuCommandId { get; private set; }
        public IReadOnlyList<CatalogItem> LastSelection { get; private set; } = [];

        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => menus.Select(Bind).ToArray();

        public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions =>
            (contextMenus ?? []).Select(Bind).ToArray();

        private TestMenuItem Bind(TestMenuItem item) => item with
        {
            Submenus = item.Submenus.Cast<TestMenuItem>().Select(Bind).ToArray(),
            Execute = (_, selection, _) =>
            {
                MenuExecutions++;
                LastMenuCommandId = item.CommandId;
                LastSelection = selection.ToArray();
                return Task.CompletedTask;
            }
        };
    }
}

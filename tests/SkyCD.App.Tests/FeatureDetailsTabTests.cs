using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.SDK.UI.Menu;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public class FeatureDetailsTabTests
{
    [Fact]
    public void PluginCommand_OpensPropertiesOnTheRequestedDetailsTab()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new FakeDetailsFeaturePlugin();
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedBrowserItem = vm.BrowserItems.First();

        PropertiesDialogRequestedEventArgs? requested = null;
        vm.PropertiesRequested += (_, args) => requested = args;

        var item = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "demo.lend");
        item.Command!.Execute(null);

        Assert.NotNull(requested);
        Assert.Equal("demo.details", requested.Dialog.InitialDetailsTabKey);
        Assert.Equal("demo.details", Assert.Single(requested.Dialog.DetailsTabs, tab => !tab.IsCore).Key);
        requested.Dialog.Dispose();
    }

    private sealed class FakeDetailsFeaturePlugin : IPropertiesTabsCapability, IMenuPluginCapability
    {
        public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;


        public IReadOnlyList<ICatalogItemPropertiesTab> GetEntryDetailsTabs(CatalogItem entry) =>
        [
            new TestPropertiesTab("demo.details", "Demo", 0, () => new TestEntryDetailsTab(() => new object()))
        ];

        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];

        public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions =>
        [
            new TestMenuItem("demo.lend", "Lend", Order: 10) { Execute = (_, selection, token) => ExecuteAsync(selection, token) }
        ];

        private Task ExecuteAsync(IReadOnlyCollection<CatalogItem> selection,
            CancellationToken cancellationToken = default)
        {
            DetailsTabRequested?.Invoke(this, new EntryDetailsTabRequestEventArgs(System.Linq.Enumerable.First(selection).Id, "demo.details"));
            return Task.CompletedTask;
        }
    }
}

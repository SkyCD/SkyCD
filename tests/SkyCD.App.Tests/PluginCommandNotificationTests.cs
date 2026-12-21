using System.Collections.Generic;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PluginCommandNotificationTests
{
    private const string Notification = "Split Catalog needs a legacy SkyCD text (.scd) catalog.";

    [Fact]
    public async Task NotificationIssuedByTheCommandOutlivesCommandCompletion()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var item = new TestMenuItem("test.notify", "Notify", "Tools")
        {
            Execute = (_, _, token) => vm.ReportCaptureMessageAsync(Notification, token)
        };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new TestPlugin(item)]));
        await vm.ExecutePluginMenuCommandAsync(item.CommandId);
        Assert.Equal(Notification, vm.StatusText);
    }

    [Fact]
    public async Task CommandWithoutNotificationCompletesWithTheDoneStatus()
    {
        var item = new TestMenuItem("test.silent", "Silent", "Tools");
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default(),
            menuExtensionManager: new MenuExtensionManager([new TestPlugin(item)]));
        await vm.ExecutePluginMenuCommandAsync(item.CommandId);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.Done), vm.StatusText);
    }

    [Fact]
    public async Task MenuCommandReceivesActiveCatalogAndSelection()
    {
        ICatalog? received = null;
        var item = new TestMenuItem("test.catalog", "Catalog", "Tools")
        {
            Execute = (catalog, _, _) => { received = catalog; return Task.CompletedTask; }
        };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default(),
            menuExtensionManager: new MenuExtensionManager([new TestPlugin(item)]));
        await vm.ExecutePluginMenuCommandAsync(item.CommandId);
        Assert.NotNull(received);
        Assert.NotEmpty(received.Items);
    }

    private sealed class TestPlugin(TestMenuItem item) : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [item];
    }
}

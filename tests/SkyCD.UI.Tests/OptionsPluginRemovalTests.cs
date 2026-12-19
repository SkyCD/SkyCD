using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #3204: uninstalling a plug-in removes only its installed-list row after the row collapses, without
/// rebuilding the list or showing the scan spinner that owns the section while a full reload runs.
/// </summary>
public sealed class OptionsPluginRemovalTests
{
    [AvaloniaFact]
    public async Task Uninstall_CollapsesOnlyTheRemovedRowWithoutReloadingTheList()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var removed = new OptionsPluginItem("Demo", "Formats", "demo v1", id: "skycd.plugin.demo",
            canBeUninstalled: true);
        var sibling = new OptionsPluginItem("Other", "Formats", "other v1", id: "skycd.plugin.other",
            canBeUninstalled: true);
        vm.SetPluginUninstaller(new FakeUninstaller());
        vm.SetPlugins([removed, sibling]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        var window = new OptionsWindow { DataContext = vm, Width = 780, Height = 620 };
        vm.ConfirmPluginUninstallAsync = _ => Task.FromResult(true);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.NotNull(vm.AnimatePluginRemovalAsync);
            var refreshes = 0;
            vm.RefreshPluginsRequested += (_, _) => refreshes++;

            var uninstall = vm.RequestPluginUninstallCommand.ExecuteAsync(null);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!uninstall.IsCompleted && DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(15);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.True(uninstall.IsCompleted, "The uninstall animation did not finish in time.");
            await uninstall;

            Assert.Equal(0, refreshes);
            Assert.False(vm.IsPluginPathScanning);
            Assert.True(vm.ShowInstalledPluginSection);
            Assert.Equal(new[] { sibling }, vm.Plugins);
            Assert.Equal(new[] { sibling }, vm.FilteredPlugins);
            Assert.Same(sibling, vm.SelectedPlugin);
            var visibleRow = Assert.Single(
                window.GetVisualDescendants().OfType<ListBoxItem>(),
                row => row.DataContext is OptionsPluginItem);
            Assert.Same(sibling, visibleRow.DataContext);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class FakeUninstaller : IPluginPackageUninstaller
    {
        public Task<PluginInstallResult> UninstallAsync(string pluginId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
    }
}

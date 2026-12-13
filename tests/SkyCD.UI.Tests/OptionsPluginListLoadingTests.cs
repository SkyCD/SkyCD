using SkyCD.Presentation.Localization;
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2440: while the Options → Plug-ins installed list is still being populated, the list area shows
/// a spinner and its own status line instead of a confirmed count and a "no matches" placeholder, which
/// reads as an empty catalog. Issue #2493: both section headers stay hidden until the pass settles, so the
/// spinner is not framed by empty Installed and Marketplace sections.
/// </summary>
public sealed class OptionsPluginListLoadingTests
{
    [AvaloniaFact]
    public async Task InstalledList_WhileScanning_ShowsASpinnerAndKeepsTheNoMatchLineHidden()
    {
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SetPluginPathScanner(async (_, _) =>
        {
            scanStarted.TrySetResult();
            await releaseScan.Task;
        });
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        var window = new OptionsWindow { DataContext = vm, Width = 780, Height = 620 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var scan = vm.ReloadPluginsAsync();
        await scanStarted.Task;
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.True(vm.ShowPluginListSection);
            Assert.DoesNotContain("0", vm.InstalledPluginsHeader);

            // Issue #2493: the scan owns the list area, so neither section frames it while it runs.
            Assert.False(vm.ShowInstalledPluginSection);
            Assert.False(vm.ShowMarketplacePluginSection);

            // The Plugins → Settings page owns a second copy of this line; only the list page may show it here.
            var scanText = LocalizationService.Current.Get(AppUiKeys.PluginScanInProgress);
            var status = Assert.Single(
                window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Text == scanText),
                text => text.IsEffectivelyVisible);
            var row = Assert.IsType<StackPanel>(status.Parent);
            Assert.Equal(Orientation.Horizontal, row.Orientation);

            var spinner = Assert.Single(row.Children.OfType<PathIcon>());
            Assert.True(spinner.IsEffectivelyVisible);
            Assert.Same(spinner, row.Children[0]);
            Assert.InRange(spinner.Bounds.Height, status.Bounds.Height * 0.7, status.Bounds.Height * 1.6);
            Assert.InRange(Math.Abs(spinner.Bounds.Center.Y - status.Bounds.Center.Y), 0, 1.5);

            var installedHeader = Assert.Single(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == vm.InstalledPluginsHeader);
            Assert.False(installedHeader.IsEffectivelyVisible);
            var marketplaceHeader = Assert.Single(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == vm.MarketplacePluginsHeader);
            Assert.False(marketplaceHeader.IsEffectivelyVisible);

            var noMatches = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == LocalizationService.Current.Get(TextKeys.PluginFilterNoMatches));
            Assert.False(noMatches.IsEffectivelyVisible);

            vm.SetPlugins([]);
            releaseScan.SetResult();
            await scan;
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsPluginPathScanning);
            Assert.True(vm.ShowInstalledPluginSection);
            Assert.True(vm.ShowMarketplacePluginSection);
            Assert.False(row.IsEffectivelyVisible);
            Assert.True(installedHeader.IsEffectivelyVisible);
            Assert.True(marketplaceHeader.IsEffectivelyVisible);
            Assert.Contains("0", vm.InstalledPluginsHeader);
            Assert.True(noMatches.IsEffectivelyVisible);
        }
        finally
        {
            releaseScan.TrySetResult();
            await scan;
            window.Close();
        }
    }
}

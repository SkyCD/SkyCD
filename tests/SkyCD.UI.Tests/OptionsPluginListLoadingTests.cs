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
/// reads as an empty catalog. The placeholder and the real count appear only once the pass settles.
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

            // The Plugins → Settings page owns a second copy of this line; only the list page may show it here.
            var scanText = LocalizationService.Current.Get(UiKeys.PluginScanInProgress);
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

            // The placeholder shares the section's list area with the spinner, so it is read from there.
            var section = Assert.IsType<StackPanel>(row.Parent);
            var noMatches = Assert.Single(section.Children.OfType<TextBlock>(),
                text => text.Text == LocalizationService.Current.Get(TextKeys.PluginFilterNoMatches));
            Assert.False(noMatches.IsEffectivelyVisible);

            vm.SetPlugins([]);
            releaseScan.SetResult();
            await scan;
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsPluginPathScanning);
            Assert.False(row.IsEffectivelyVisible);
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

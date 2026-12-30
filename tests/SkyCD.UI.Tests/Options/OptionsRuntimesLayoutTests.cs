using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.Runtime.Environments.Providers.NodeJs;
using SkyCD.Runtime.Environments.Providers.Python;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using SkyCD.UI.Controls.Grids;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsRuntimesLayoutTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public async Task RuntimeSelectorsFitAtMinimumOptionsWidth(string language)
    {
        var localization = LocalizationService.Current;
        var originalServiceCulture = localization.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(language));
            using var workspace = new TestWorkspace();
            using var vm = new OptionsDialogViewModel(["English"]);
            vm.SetRuntimeService(new ExternalRuntimeService(workspace.Root));
            Assert.DoesNotContain(vm.SettingCategories, category => category.Id == "runtimes");
            vm.SetRuntimeRequirements([typeof(NodeJsRuntimeProvider)]);
            Assert.Single(vm.VisibleRuntimeRows);
            vm.SetRuntimeRequirements([typeof(NodeJsRuntimeProvider), typeof(PythonRuntimeProvider)]);
            var window = new OptionsWindow { DataContext = vm };
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            try
            {
                vm.SelectedSettingCategory = Assert.Single(vm.SettingCategories, category => category.Id == "runtimes");
                // Discovery can replace the grid rows while refreshing installed runtimes.
                await Task.WhenAll(vm.VisibleRuntimeRows.Select(WaitForRuntimeRefreshAsync));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var localSelectors = window.GetVisualDescendants().OfType<RadioButton>()
                    .Where(button => button.IsEffectivelyVisible && button.DataContext is RuntimeInstallationRow { IsLocal: true })
                    .ToArray();
                Assert.Equal(2, localSelectors.Length);
                Assert.All(localSelectors, button =>
                {
                    var cell = Assert.IsType<Border>(button.GetVisualParent());
                    var outline = Assert.Single(button.GetVisualDescendants().OfType<Ellipse>(),
                        ellipse => ellipse.Name == "border");
                    var center = outline.TranslatePoint(new Point(outline.Bounds.Width / 2, outline.Bounds.Height / 2), cell);
                    Assert.True(center.HasValue);
                    Assert.InRange(center.Value.X - cell.Bounds.Width / 2, -1, 1);
                    Assert.InRange(center.Value.Y - cell.Bounds.Height / 2, -1, 1);
                });
                var grids = window.GetVisualDescendants().OfType<SkyGrid>()
                    .Where(grid => grid.IsEffectivelyVisible).ToArray();
                Assert.Equal(2, grids.Length);
                Assert.All(grids, grid => Assert.Equal(5, grid.Items.Count));
                Assert.True(vm.HasVisibleCategoryContent);

                var versionCell = window.GetVisualDescendants().OfType<Border>().First(
                    border => border.Classes.Contains("runtime-version") &&
                        ReferenceEquals(border.DataContext, localSelectors[0].DataContext));
                var outline = Assert.Single(versionCell.GetVisualDescendants().OfType<Border>(),
                    border => border.Classes.Contains("runtime-validation-outline"));
                Assert.False(outline.IsVisible);
                var versionBounds = versionCell.Bounds;
                var row = Assert.IsType<RuntimeInstallationRow>(versionCell.DataContext);
                row.ValidationMessage = localization.Get(AppUiKeys.RuntimeSelectionRequiresInstall);
                // Showing the outline can queue a separate layout pass after the binding updates.
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                    if (outline.IsArrangeValid && outline.Bounds.Width > 0 && outline.Bounds.Height > 0)
                    {
                        break;
                    }
                }

                Assert.True(outline.IsArrangeValid && outline.Bounds.Width > 0 && outline.Bounds.Height > 0,
                    "The visible runtime validation outline was not arranged.");

                Assert.Equal(versionBounds, versionCell.Bounds);
                Assert.True(outline.IsEffectivelyVisible);
                Assert.Equal(versionCell.Bounds.Deflate(versionCell.BorderThickness).Size, outline.Bounds.Size);
                Assert.True(outline.TryFindResource("SkyErrorForeground", outline.ActualThemeVariant, out var errorBrush));
                Assert.Equal(errorBrush, outline.BorderBrush);
                Assert.Equal(row.ValidationMessage, AutomationProperties.GetHelpText(versionCell));
                Assert.Equal(row.ValidationMessage, ToolTip.GetTip(versionCell));
                Assert.True(versionCell.Focus());
                Assert.True(ToolTip.GetIsOpen(versionCell));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            localization.SetCulture(originalServiceCulture);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }

    private static async Task WaitForRuntimeRefreshAsync(RuntimeRowViewModel runtime)
    {
        if (!runtime.IsBusy)
        {
            return;
        }

        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(RuntimeRowViewModel.IsBusy) && !runtime.IsBusy)
            {
                refreshed.TrySetResult();
            }
        }

        runtime.PropertyChanged += OnPropertyChanged;
        try
        {
            await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            runtime.PropertyChanged -= OnPropertyChanged;
        }
    }
}

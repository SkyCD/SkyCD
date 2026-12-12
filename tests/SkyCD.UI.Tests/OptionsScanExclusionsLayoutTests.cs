using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Controls.Inputs;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>Issue #931: each scan page scrolls inside the page instead of painting over the Save/Cancel footer.</summary>
public sealed class OptionsScanExclusionsLayoutTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [AvaloniaFact]
    public void ScanSettings_ShowsTheGeneralOptionsAboveTheFooter()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanCategoryId);

            var scroll = FindSettingsScroll(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);
            var visibleChecks = scroll.GetVisualDescendants().OfType<CheckBox>()
                .Where(checkBox => checkBox.IsEffectivelyVisible)
                .ToArray();

            Assert.True(scroll.IsEffectivelyVisible);
            Assert.Equal(2, visibleChecks.Length);
            Assert.False(FindExclusionsScroll(window).IsEffectivelyVisible);
            Assert.False(FindRulesGrid(window).IsEffectivelyVisible);
            Assert.False(FindCompletionScroll(window).IsEffectivelyVisible);
            Assert.False(FindNewItemScroll(window).IsEffectivelyVisible);
            Assert.All(visibleChecks, checkBox =>
                Assert.True(TranslateBottom(checkBox, window) <= saveButton.TranslatePoint(default, window)!.Value.Y));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScanExclusions_ScrollWithinThePageAndKeepTheFooterClear()
    {
        var window = ShowScanWindow(out var viewModel, height: 220);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanExclusionsCategoryId);

            var scroll = FindExclusionsScroll(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);

            Assert.True(scroll.IsEffectivelyVisible);
            Assert.Equal(ScrollBarVisibility.Auto, scroll.VerticalScrollBarVisibility);
            Assert.True(scroll.Bounds.Height > 0);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height,
                $"Expected scrollable exclusion settings ({scroll.Extent.Height} > {scroll.Viewport.Height}); window {window.Bounds.Height} client {window.ClientSize.Height}.");
            Assert.False(FindSettingsScroll(window).IsEffectivelyVisible);
            Assert.False(FindRulesGrid(window).IsEffectivelyVisible);
            Assert.False(FindCompletionScroll(window).IsEffectivelyVisible);
            Assert.True(TranslateBottom(scroll, window) <= saveButton.TranslatePoint(default, window)!.Value.Y,
                "The scan exclusions must not reach the footer.");
            Assert.False(FindNewItemScroll(window).IsEffectivelyVisible);

            var visibleChecks = scroll.GetVisualDescendants().OfType<CheckBox>()
                .Where(checkBox => checkBox.IsEffectivelyVisible)
                .ToArray();
            var lastCheck = visibleChecks[^1];

            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();

            Assert.InRange(lastCheck.TranslatePoint(default, scroll)!.Value.Y, 0, scroll.Viewport.Height);
            Assert.True(TranslateBottom(lastCheck, scroll) <= scroll.Viewport.Height + 0.5,
                $"The last option ({TranslateBottom(lastCheck, scroll)}) must land inside the viewport ({scroll.Viewport.Height}).");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void HiddenSystemPolicySelectsAndClearsTheBoundIndex()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanExclusionsCategoryId);
            viewModel.SelectedHiddenSystemPolicyIndex = -1;
            var picker = Assert.Single(FindExclusionsScroll(window).GetVisualDescendants().OfType<LabeledSelect>());
            var clear = picker.FindControl<Button>("ClearButton")!;
            Assert.False(clear.IsVisible);

            picker.FindControl<ToggleButton>("DropdownButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var first = picker.FindControl<StackPanel>("OptionRows")!.Children.OfType<Button>().First();
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0, viewModel.SelectedHiddenSystemPolicyIndex);
            Assert.True(clear.IsVisible);

            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(-1, viewModel.SelectedHiddenSystemPolicyIndex);
            Assert.False(clear.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScanRules_FillThePageWithoutCoveringTheFooter()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanRulesCategoryId);

            var rulesGrid = FindRulesGrid(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);

            Assert.True(rulesGrid.IsEffectivelyVisible);
            Assert.True(rulesGrid.Bounds.Height > 0);
            Assert.False(FindSettingsScroll(window).IsEffectivelyVisible);
            Assert.False(FindExclusionsScroll(window).IsEffectivelyVisible);
            Assert.False(FindCompletionScroll(window).IsEffectivelyVisible);
            Assert.True(TranslateBottom(rulesGrid, window) <= saveButton.TranslatePoint(default, window)!.Value.Y,
                "The rules table must not reach the footer.");
            Assert.False(FindNewItemScroll(window).IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScanCompletion_ShowsOnlyTheFinishActionsAboveTheFooter()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanCompletionCategoryId);

            var scroll = FindCompletionScroll(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);
            var visibleChecks = scroll.GetVisualDescendants().OfType<CheckBox>()
                .Where(checkBox => checkBox.IsEffectivelyVisible)
                .ToArray();

            Assert.True(scroll.IsEffectivelyVisible);
            Assert.Equal(3, visibleChecks.Length);
            Assert.False(FindSettingsScroll(window).IsEffectivelyVisible);
            Assert.False(FindExclusionsScroll(window).IsEffectivelyVisible);
            Assert.False(FindRulesGrid(window).IsEffectivelyVisible);
            Assert.False(FindNewItemScroll(window).IsEffectivelyVisible);
            Assert.All(visibleChecks, checkBox =>
                Assert.True(TranslateBottom(checkBox, window) <= saveButton.TranslatePoint(default, window)!.Value.Y));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScanNewItem_ShowsOnlyTheMetadataToggleAboveTheFooter()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanNewItemCategoryId);

            var scroll = FindNewItemScroll(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);
            var visibleChecks = scroll.GetVisualDescendants().OfType<CheckBox>()
                .Where(checkBox => checkBox.IsEffectivelyVisible)
                .ToArray();

            Assert.True(scroll.IsEffectivelyVisible);
            Assert.Single(visibleChecks);
            Assert.False(FindSettingsScroll(window).IsEffectivelyVisible);
            Assert.False(FindExclusionsScroll(window).IsEffectivelyVisible);
            Assert.False(FindRulesGrid(window).IsEffectivelyVisible);
            Assert.False(FindCompletionScroll(window).IsEffectivelyVisible);
            Assert.All(visibleChecks, checkBox =>
                Assert.True(TranslateBottom(checkBox, window) <= saveButton.TranslatePoint(default, window)!.Value.Y));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScanPerformance_ShowsOnlyTheWorkerAndCpuControlsAboveTheFooter()
    {
        var window = ShowScanWindow(out var viewModel);
        try
        {
            Select(viewModel, OptionsDialogViewModel.ScanPerformanceCategoryId);

            var scroll = FindPerformanceScroll(window);
            var saveButton = window.GetVisualDescendants().OfType<Button>()
                .Single(control => control.IsDefault);
            var visibleNumericInputs = scroll.GetVisualDescendants().OfType<NumericUpDown>()
                .Where(input => input.IsEffectivelyVisible)
                .ToArray();

            Assert.True(scroll.IsEffectivelyVisible);
            Assert.Equal(3, visibleNumericInputs.Length);
            Assert.False(FindSettingsScroll(window).IsEffectivelyVisible);
            Assert.False(FindExclusionsScroll(window).IsEffectivelyVisible);
            Assert.False(FindRulesGrid(window).IsEffectivelyVisible);
            Assert.False(FindCompletionScroll(window).IsEffectivelyVisible);
            Assert.False(FindNewItemScroll(window).IsEffectivelyVisible);
            Assert.All(visibleNumericInputs, input =>
                Assert.True(TranslateBottom(input, window) <= saveButton.TranslatePoint(default, window)!.Value.Y));
        }
        finally
        {
            window.Close();
        }
    }

    private static OptionsWindow ShowScanWindow(out OptionsDialogViewModel viewModel, double height = 520)
    {
        viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetScanExclusionRules([
            new ScanExclusionRuleDocument { Id = "rule-1", Pattern = "*.tmp" },
            new ScanExclusionRuleDocument { Id = "rule-2", Pattern = "bin", EntryType = "Folder" }
        ]);
        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        window.MinHeight = height;
        window.MaxHeight = height;
        window.Width = 760;
        window.Height = height;
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Select(OptionsDialogViewModel viewModel, string categoryId)
    {
        viewModel.SelectedSettingCategory = viewModel.SettingCategories.Single(category => category.Id == categoryId);
        Dispatcher.UIThread.RunJobs();
    }

    private static ScrollViewer FindSettingsScroll(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "ScanSettingsScrollViewer");

    private static ScrollViewer FindExclusionsScroll(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "ScanExclusionsScrollViewer");

    private static ScrollViewer FindPerformanceScroll(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "ScanPerformanceScrollViewer");

    private static ScrollViewer FindCompletionScroll(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "ScanCompletionScrollViewer");

    private static ScrollViewer FindNewItemScroll(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "ScanNewItemScrollViewer");

    private static SkyGrid FindRulesGrid(OptionsWindow window) =>
        window.GetVisualDescendants().OfType<SkyGrid>().Single(control => control.Name == "ScanExclusionRulesList");

    private static double TranslateBottom(Visual visual, Visual relativeTo) =>
        visual.TranslatePoint(new Point(0, visual.Bounds.Height), relativeTo)!.Value.Y;
}

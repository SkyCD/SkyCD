using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2509: an editable grid row keeps its height and its neighbours when a validation message
/// appears. The message lives in a focusable indicator beside the editor, so pointer users read it
/// from the tooltip, keyboard users open the same tooltip with focus, and screen readers hear it as
/// the indicator's accessible name.
/// </summary>
public sealed class OptionsGridValidationIndicatorTests
{
    [AvaloniaFact]
    public void CustomPropertyNameErrorKeepsTheRowAndNeighbourStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddCustomPropertyCommand.Execute(null);
        model.AddCustomPropertyCommand.Execute(null);
        model.RestoreSettingCategory("custom-properties", 0);
        var row = model.CustomProperties[0];
        var neighbour = model.CustomProperties[1];

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var rowItem = ContainerFor(table, row);
        var neighbourBounds = BoundsRelativeTo(ContainerFor(table, neighbour), table);
        var height = rowItem.Bounds.Height;

        model.ValidateCustomProperty(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.NameValidationMessage);
        Assert.Equal(neighbourBounds, BoundsRelativeTo(ContainerFor(table, neighbour), table));
    }

    [AvaloniaFact]
    public void StatusIconErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddStatusVariantCommand.Execute(null);
        model.RestoreSettingCategory("statuses", 0);
        var row = Assert.IsType<StatusVariantItemViewModel>(model.SelectedStatusVariant);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidateStatus(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.IconGlyphValidationMessage);
    }

    [AvaloniaFact]
    public void RequiredFieldTypeErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.AddRequiredFieldRuleCommand.Execute(null);
        model.RestoreSettingCategory("required-fields", 0);
        var row = Assert.IsType<RequiredFieldRuleRow>(model.SelectedRequiredFieldRow);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidateRequiredFieldType(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.FileTypeValidationMessage);
    }

    [AvaloniaFact]
    public void ScanRulePatternErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddScanExclusionRuleCommand.Execute(null);
        model.RestoreSettingCategory("scan-rules", 0);
        var row = Assert.IsType<ScanExclusionRuleItemViewModel>(model.SelectedScanExclusionRule);
        row.Pattern = string.Empty;

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidateScanRule(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.PatternValidationMessage);
    }

    [AvaloniaFact]
    public void AiExclusionMimeErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetAiDescriptionAvailable(true);
        model.AddAiScanExclusionCommand.Execute(null);
        model.RestoreSettingCategory("ai-description", 0);
        var row = Assert.IsType<AiScanExclusionItemViewModel>(model.SelectedAiScanExclusion);
        row.MimeType = string.Empty;

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidateAiScanExclusion(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.MimeTypeValidationMessage);
    }

    [AvaloniaFact]
    public void PluginRepositoryUrlErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetPluginRepositories(["not-a-url"]);
        model.SelectedSettingCategory = model.SettingCategories.Single(category => category.Id == "plugins-settings");
        var row = model.PluginRepositories.Single(entry => !entry.IsBuiltIn);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidatePluginRepository(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertIndicatorShowsMessage(ContainerFor(table, row), height, row.Error);
    }

    private static void AssertIndicatorShowsMessage(ListBoxItem row, double heightBefore, string? message)
    {
        Assert.False(string.IsNullOrEmpty(message));
        Assert.Equal(heightBefore, row.Bounds.Height, 1);

        var indicator = Assert.Single(row.GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("grid-validation-indicator") && border.IsEffectivelyVisible);
        Assert.Equal(message, AutomationProperties.GetName(indicator));
        Assert.Equal(message, ToolTip.GetTip(indicator));

        // Keyboard access: the indicator takes focus and opens the same message as a tooltip.
        Assert.True(indicator.Focusable);
        Assert.True(indicator.Focus());
        Dispatcher.UIThread.RunJobs();
        Assert.True(indicator.IsFocused);
        Assert.True(ToolTip.GetIsOpen(indicator));

        // Screen readers read the message from the editor too, even before the indicator gets focus.
        var grid = Assert.IsType<Grid>(indicator.Parent);
        var editor = Assert.Single(grid.GetVisualChildren().OfType<Control>(),
            control => control is not Border);
        Assert.Equal(message, AutomationProperties.GetHelpText(editor));
    }

    private static OptionsWindowFixture ShowWindow(OptionsDialogViewModel model)
    {
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return new OptionsWindowFixture(window);
    }

    private static SkyGrid VisibleGrid(Window window) =>
        Assert.Single(window.GetVisualDescendants().OfType<SkyGrid>(), grid => grid.IsEffectivelyVisible);

    private static ListBoxItem ContainerFor(SkyGrid table, object item) =>
        table.GetRealizedContainers().OfType<ListBoxItem>()
            .Single(container => ReferenceEquals(container.DataContext, item));

    private static Rect BoundsRelativeTo(Visual visual, Visual ancestor) =>
        new(visual.TranslatePoint(default, ancestor)!.Value, visual.Bounds.Size);

    private sealed class OptionsWindowFixture(OptionsWindow window) : IDisposable
    {
        public OptionsWindow Window { get; } = window;

        public void Dispose() => Window.Close();
    }
}

using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Core.Media;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// An invalid grid field shows its message without moving or resizing the row.
/// </summary>
public sealed class OptionsGridValidationTests
{
    [AvaloniaFact]
    public void MimeTypeFormValidatesEachFieldWhenTabLeavesIt()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(new MimeTypeRegistry());
        model.RestoreSettingCategory("mime-types");
        model.BeginAddMimeMappingCommand.Execute(null);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var fields = window.GetVisualDescendants().OfType<TextBox>()
            .Where(field => field.IsEffectivelyVisible && AutomationProperties.GetName(field) is "MIME type" or "File extensions")
            .ToArray();
        Assert.Equal(2, fields.Length);
        Assert.True(fields[0].Focus());

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(fields[1].IsFocused);
        AssertValidationCallout(fields[0], model.MimeTypeValidationMessage);
        Assert.Null(model.MimeExtensionsValidationMessage);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(fields[1].IsFocused);
        AssertValidationCallout(fields[1], model.MimeExtensionsValidationMessage);
    }

    [AvaloniaFact]
    public void CustomPropertyNameErrorKeepsTheRowAndNeighbourStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddCustomPropertyCommand.Execute(null);
        model.AddCustomPropertyCommand.Execute(null);
        model.RestoreSettingCategory("custom-properties");
        var row = model.CustomProperties[0];
        var neighbour = model.CustomProperties[1];

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var rowItem = ContainerFor(table, row);
        var neighbourBounds = BoundsRelativeTo(ContainerFor(table, neighbour), table);
        var height = rowItem.Bounds.Height;

        TabFromFirstField(window, rowItem);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertFieldShowsMessage(ContainerFor(table, row), height, row.NameValidationMessage);
        Assert.Equal(neighbourBounds, BoundsRelativeTo(ContainerFor(table, neighbour), table));
    }

    [AvaloniaFact]
    public void StatusIconErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddStatusVariantCommand.Execute(null);
        model.RestoreSettingCategory("statuses");
        var row = Assert.IsType<StatusVariantItemViewModel>(model.SelectedStatusVariant);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        model.ValidateStatus(row);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertFieldShowsMessage(ContainerFor(table, row), height, row.IconGlyphValidationMessage);
    }

    [AvaloniaFact]
    public void RequiredFieldTypeErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.AddRequiredFieldRuleCommand.Execute(null);
        model.RestoreSettingCategory("required-fields");
        var row = Assert.IsType<RequiredFieldRuleRow>(model.SelectedRequiredFieldRow);

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        TabFromFirstField(window, ContainerFor(table, row));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertFieldShowsMessage(ContainerFor(table, row), height, row.FileTypeValidationMessage);
    }

    [AvaloniaFact]
    public void ScanRulePatternErrorKeepsTheRowStable()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddScanExclusionRuleCommand.Execute(null);
        model.RestoreSettingCategory("scan-rules");
        var row = Assert.IsType<ScanExclusionRuleItemViewModel>(model.SelectedScanExclusionRule);
        row.Pattern = string.Empty;

        using var fixture = ShowWindow(model);
        var window = fixture.Window;
        var table = VisibleGrid(window);
        var height = ContainerFor(table, row).Bounds.Height;

        TabFromFirstField(window, ContainerFor(table, row));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertFieldShowsMessage(ContainerFor(table, row), height, row.PatternValidationMessage);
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

        AssertFieldShowsMessage(ContainerFor(table, row), height, row.Error);
    }

    private static void TabFromFirstField(Window window, ListBoxItem row)
    {
        var field = row.GetVisualDescendants().OfType<TextBox>().First();
        Assert.True(field.Focus());
        Assert.DoesNotContain("invalid", field.Classes);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(field.IsFocused);
    }

    private static void AssertValidationCallout(Control editor, string? message)
    {
        Assert.False(string.IsNullOrEmpty(message));
        Assert.Contains("invalid", editor.Classes);
        var field = Assert.Single(editor.GetVisualAncestors().OfType<LabeledInput>());
        var popup = field.FindControl<Popup>("FeedbackPopup")!;
        Assert.True(popup.IsOpen);
        Assert.Equal(message, field.FindControl<TextBlock>("FeedbackText")!.Text);
        Assert.Equal(message, AutomationProperties.GetHelpText(editor));
    }

    private static void AssertFieldShowsMessage(ListBoxItem row, double heightBefore, string? message)
    {
        Assert.Equal(heightBefore, row.Bounds.Height, 1);

        var editor = Assert.Single(row.GetVisualDescendants().OfType<Control>(),
            control => control.Classes.Contains("grid-editor") && control.Classes.Contains("invalid"));
        var usesCallout = editor.GetVisualAncestors().OfType<LabeledInput>().Any();
        if (usesCallout)
        {
            AssertValidationCallout(editor, message);
        }
        else
        {
            Assert.False(string.IsNullOrEmpty(message));
            Assert.Equal(message, ToolTip.GetTip(editor));
            Assert.Equal(message, AutomationProperties.GetHelpText(editor));
            Assert.Equal(PlacementMode.Top, ToolTip.GetPlacement(editor));
        }

        if (editor is TextBox textBox)
        {
            Assert.True(textBox.Focus());
            Dispatcher.UIThread.RunJobs();
            if (!usesCallout)
            {
                Assert.True(ToolTip.GetIsOpen(textBox));
            }
            var outline = Assert.Single(textBox.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "border");
            Assert.True(textBox.TryFindResource("SkyErrorForeground", textBox.ActualThemeVariant, out var errorBrush));
            Assert.Equal(errorBrush, outline.BorderBrush);
        }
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

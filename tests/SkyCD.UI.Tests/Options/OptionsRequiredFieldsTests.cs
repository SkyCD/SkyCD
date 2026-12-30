using SkyCD.Presentation.Localization;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsRequiredFieldsTests
{
    private static readonly string[] BuiltInChoices =
        ["Album", "Artist", "Author", "Comments", "Description", "Genre", "Rating", "Tags", "Title"];

    [AvaloniaFact]
    public void RequiredFieldsOfferChoicesAndSaveTheToggledSelection()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields");
        var fallback = model.RequiredFieldRows.Single(row => row.FileType == "*/*");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.True(model.ShowRequiredFieldsSection);
            var dropdown = FindFieldDropdown(window, fallback);
            Assert.Equal("Required fields", AutomationProperties.GetName(dropdown));
            Assert.Equal(BuiltInChoices, fallback.FieldOptions.Select(static option => option.Label));

            Assert.Equal("Description", dropdown.FindControl<TextBlock>("SelectionText")!.Text);

            var list = OpenDropdown(dropdown);
            var title = fallback.FieldOptions.Single(static option => option.Label == "Title");
            ToggleFromKeyboard(list, "Title");
            Dispatcher.UIThread.RunJobs();

            Assert.True(title.IsSelected);
            Assert.Equal("Description, Title", dropdown.FindControl<TextBlock>("SelectionText")!.Text);
            Assert.Equal(new[] { "Description", "Title" },
                model.GetRequiredFieldRules().Single(rule => rule.FileType == "*/*").Fields);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void KeyboardNavigationTogglesHighlightedChoiceAndCanEmptyARule()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields");
        var fallback = model.RequiredFieldRows.Single(row => row.FileType == "*/*");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, fallback);
            var field = dropdown.FindControl<TextBox>("SearchBox")!;
            var list = OpenDropdown(dropdown);
            var album = fallback.FieldOptions.Single(static option => option.Label == "Album");

            RaiseKey(field, Key.Down);
            Dispatcher.UIThread.RunJobs();
            var choice = FindChoice(list, "Album");
            Assert.True(choice.IsFocused);

            PressChoice(choice);
            Dispatcher.UIThread.RunJobs();
            Assert.True(album.IsSelected);
            Assert.Equal("Album, Description", dropdown.FindControl<TextBlock>("SelectionText")!.Text);

            // Leaving the field commits the summary and a second focus pass starts from a clean filter, so the
            // already-selected first choice can be stepped onto and toggled off again.
            FocusMimeCell(window, "*/*");
            Assert.Equal("Album, Description", dropdown.FindControl<TextBlock>("SelectionText")!.Text);

            list = OpenDropdown(dropdown);
            RaiseKey(field, Key.Down);
            Dispatcher.UIThread.RunJobs();
            choice = FindChoice(list, "Album");
            Assert.True(choice.IsFocused);
            PressChoice(choice);
            Dispatcher.UIThread.RunJobs();
            Assert.False(album.IsSelected);

            ToggleFromKeyboard(list, "Description");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Select required fields", dropdown.FindControl<TextBlock>("SelectionText")!.Text);
            Assert.Empty(model.GetRequiredFieldRules().Single(rule => rule.FileType == "*/*").Fields);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PointerClickOnAChoiceCheckBoxTogglesIt()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields");
        var fallback = model.RequiredFieldRows.Single(row => row.FileType == "*/*");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, fallback);
            var list = OpenDropdown(dropdown);

            ClickCheckBox(list, "Artist");
            ClickCheckBox(list, "Tags");

            Assert.Equal(["Artist", "Description", "Tags"], fallback.SelectedFieldNames);
            Assert.Equal(["Artist", "Description", "Tags"],
                model.GetRequiredFieldRules().Single(rule => rule.FileType == "*/*").Fields);

            // Leaving the field closes the popup so the next focus pass starts from an unfiltered list.
            FocusMimeCell(window, "*/*");
            list = OpenDropdown(dropdown);
            ClickCheckBox(list, "Description");

            Assert.Equal(["Artist", "Tags"], fallback.SelectedFieldNames);
            Assert.Equal(["Artist", "Tags"],
                model.GetRequiredFieldRules().Single(rule => rule.FileType == "*/*").Fields);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UnknownSavedNamesStaySelectedAndScanOwnedNamesBlockSaving()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(
        [
            new RequiredFieldRuleDocument { FileType = "video/*", Fields = ["Owner", KnownPropertyKeys.FullName] }
        ]);
        model.RestoreSettingCategory("required-fields");
        var row = Assert.Single(model.RequiredFieldRows);
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, row);

            // "Owner" was a custom property that no longer exists and KnownPropertyKeys.FullName is scan-owned: both stay
            // visible and selected instead of being dropped when the rule is saved.
            Assert.Equal([KnownPropertyKeys.FullName, "Owner"], row.SelectedFieldNames);
            Assert.Equal("full_name, Owner", dropdown.FindControl<TextBlock>("SelectionText")!.Text);

            model.ValidateRequiredFieldNames(row);
            Assert.Equal(LabeledTextBoxState.Error, dropdown.State);
            AssertFieldNamesCallout(dropdown, row.FieldNamesValidationMessage);
            Assert.False(string.IsNullOrEmpty(row.FieldNamesValidationMessage));

            model.ConfirmCommand.Execute(null);
            Assert.False(model.DialogAccepted);

            var list = OpenDropdown(dropdown);
            ToggleFromKeyboard(list, KnownPropertyKeys.FullName);
            model.ConfirmCommand.Execute(null);

            Assert.True(model.DialogAccepted);
            Assert.Equal(["Owner"], model.GetRequiredFieldRules().Single().Fields);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FieldNamesErrorFollowsFocusAndClearsWhenLeavingThePage()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(
        [
            new RequiredFieldRuleDocument { FileType = "video/*", Fields = ["Title", KnownPropertyKeys.FullName] }
        ]);
        model.RestoreSettingCategory("required-fields");
        var row = Assert.Single(model.RequiredFieldRows);
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, row);
            Assert.Equal(LabeledTextBoxState.Normal, dropdown.State);
            var height = dropdown.Bounds.Height;

            var field = dropdown.FindControl<TextBox>("SearchBox")!;
            Assert.True(field.Focus());
            FocusMimeCell(window, "video/*");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(LabeledTextBoxState.Error, dropdown.State);
            AssertFieldNamesCallout(dropdown, row.FieldNamesValidationMessage);
            window.UpdateLayout();
            Assert.Equal(height, dropdown.Bounds.Height, 1);

            model.RestoreSettingCategory("custom-properties");
            model.RestoreSettingCategory("required-fields");
            Dispatcher.UIThread.RunJobs();
            Assert.All(model.RequiredFieldRows, saved => Assert.Null(saved.FieldNamesValidationMessage));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DuplicateMimeTypesStillPreventSaving()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.AddRequiredFieldRuleCommand.Execute(null);
        var added = Assert.IsType<RequiredFieldRuleRow>(model.SelectedRequiredFieldRow);
        added.FileType = " VIDEO/* ";

        model.ConfirmCommand.Execute(null);

        Assert.False(model.DialogAccepted);
        Assert.True(model.ShowRequiredFieldsSection);
        Assert.True(model.ShowRequiredFieldError);
    }

    [AvaloniaFact]
    public void RequiredFieldsActionsMatchSharedIconActionPattern()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetRequiredFieldRules(null);
        model.RestoreSettingCategory("required-fields");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var section = Assert.Single(window.GetVisualDescendants().OfType<Grid>(),
                grid => Equals(grid.Tag, "options:required-fields"));
            var buttons = section.GetVisualDescendants().OfType<Button>()
                .Where(button => ReferenceEquals(button.Command, model.AddRequiredFieldRuleCommand)
                    || ReferenceEquals(button.Command, model.ResetRequiredFieldRulesCommand))
                .ToList();
            var restore = Assert.Single(buttons,
                button => ReferenceEquals(button.Command, model.ResetRequiredFieldRulesCommand));
            var add = Assert.Single(buttons,
                button => ReferenceEquals(button.Command, model.AddRequiredFieldRuleCommand));

            // Shared icon-action pattern from the sibling lists: icon-only buttons
            // carry a tooltip and an accessible name.
            foreach (var (button, key) in new[] { (restore, AppUiKeys.ResetRequiredFields), (add, AppUiKeys.AddRule) })
            {
                Assert.Contains("icon-action", button.Classes);
                Assert.Equal(LocalizationService.Current.Get(key), AutomationProperties.GetName(button));
                Assert.Equal(LocalizationService.Current.Get(key), ToolTip.GetTip(button));
            }

            // Restore comes first, matching the statuses and MIME type lists.
            var panel = Assert.IsType<StackPanel>(restore.Parent);
            Assert.Same(panel, Assert.IsType<StackPanel>(add.Parent));
            Assert.True(panel.Children.IndexOf(restore) < panel.Children.IndexOf(add));

            // Behavior is preserved: add appends a rule and restore returns to the defaults.
            var count = model.RequiredFieldRows.Count;
            model.AddRequiredFieldRuleCommand.Execute(null);
            Assert.Equal(count + 1, model.RequiredFieldRows.Count);
            model.ResetRequiredFieldRulesCommand.Execute(null);
            Assert.Equal(RequiredFieldRules.CreateDefaults().Count, model.RequiredFieldRows.Count);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertFieldNamesCallout(LabeledSelect dropdown, string? message)
    {
        var field = Assert.Single(dropdown.GetVisualDescendants().OfType<LabeledInput>());
        Assert.True(field.FindControl<Popup>("FeedbackPopup")!.IsOpen);
        Assert.Equal(message, field.FindControl<TextBlock>("FeedbackText")!.Text);
        Assert.Equal(message, AutomationProperties.GetHelpText(dropdown.FindControl<TextBox>("SearchBox")!));
    }

    private static LabeledSelect FindFieldDropdown(Window window, RequiredFieldRuleRow row) =>
        Assert.Single(window.GetVisualDescendants().OfType<LabeledSelect>(),
            control => ReferenceEquals(control.ItemsSource, row.FieldOptions));

    private static StackPanel OpenDropdown(LabeledSelect dropdown)
    {
        var popup = dropdown.FindControl<Popup>("OptionsPopup")!;
        var search = dropdown.FindControl<TextBox>("SearchBox")!;
        Assert.True(search.Focus());
        if (!popup.IsOpen)
        {
            RaiseKey(search, Key.Down);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(popup.IsOpen);
        return dropdown.FindControl<StackPanel>("OptionRows")!;
    }

    private static CheckBox FindChoice(StackPanel list, string label) =>
        Assert.Single(list.Children.OfType<CheckBox>(), choice => AutomationProperties.GetName(choice) == label);

    private static void ToggleFromKeyboard(StackPanel list, string label)
    {
        var choice = FindChoice(list, label);
        Assert.True(choice.Focus());
        PressChoice(choice);
    }

    private static void PressChoice(CheckBox choice)
    {
        var root = TopLevel.GetTopLevel(choice)!;
        root.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        root.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Dispatcher.UIThread.RunJobs();
    }

    private static void RaiseKey(Control target, Key key) => target.RaiseEvent(new KeyEventArgs
    {
        RoutedEvent = InputElement.KeyDownEvent,
        Key = key,
        KeyModifiers = KeyModifiers.None
    });

    /// <summary>Moves focus to the MIME cell of a rule, which closes the choices popup of its dropdown.</summary>
    private static void FocusMimeCell(Window window, string mimeType)
    {
        var cell = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(),
            box => box.IsEffectivelyVisible && box.Text == mimeType);
        Assert.True(cell.Focus());
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Clicks a rendered choice through the headless input stack, so popup hit-testing and pointer routing are
    /// exercised the way a user click is.
    /// </summary>
    private static void ClickCheckBox(StackPanel list, string label)
    {
        var target = FindChoice(list, label);
        Assert.True(target.IsEffectivelyVisible);

        target.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var root = TopLevel.GetTopLevel(target)!;
        root.UpdateLayout();
        var point = target.TranslatePoint(new Point(target.Padding.Left + 4, target.Bounds.Height / 2), root)
            ?? throw new System.InvalidOperationException("The choice must belong to the popup visual tree.");
        root.MouseMove(point);
        root.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        root.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}

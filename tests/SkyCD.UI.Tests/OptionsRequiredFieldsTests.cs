using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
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
using SkyCD.UI.Controls.Selectors.MultiSelectDropdown;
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
        model.RestoreSettingCategory("required-fields", 0);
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

            var field = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            Assert.Equal("Description", field.Text);

            var list = OpenDropdown(dropdown);
            var title = fallback.FieldOptions.Single(static option => option.Label == "Title");
            list.SelectedItem = title;
            RaiseKey(list, Key.Enter);
            Dispatcher.UIThread.RunJobs();

            Assert.True(title.IsSelected);
            Assert.Equal("Description, Title", field.Text);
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
        model.RestoreSettingCategory("required-fields", 0);
        var fallback = model.RequiredFieldRows.Single(row => row.FileType == "*/*");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, fallback);
            var field = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            var list = OpenDropdown(dropdown);
            var album = fallback.FieldOptions.Single(static option => option.Label == "Album");

            RaiseKey(field, Key.Down);
            Dispatcher.UIThread.RunJobs();
            list.UpdateLayout();
            Assert.Same(album, list.SelectedItem);
            Assert.Equal("Album", AutomationProperties.GetName(list.ContainerFromIndex(0)!));

            RaiseKey(list, Key.Enter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(album.IsSelected);
            Assert.Equal("Album, Description", field.Text);

            // Leaving the field commits the summary and a second focus pass starts from a clean filter, so the
            // already-selected first choice can be stepped onto and toggled off again.
            FocusMimeCell(window, "*/*");
            Assert.Equal("Album, Description", field.Text);

            list = OpenDropdown(dropdown);
            RaiseKey(field, Key.Down);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(album, list.SelectedItem);
            RaiseKey(list, Key.Enter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(album.IsSelected);

            list.SelectedItem = fallback.FieldOptions.Single(static option => option.Label == "Description");
            RaiseKey(list, Key.Enter);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Select required fields", field.Text);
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
        model.RestoreSettingCategory("required-fields", 0);
        var fallback = model.RequiredFieldRows.Single(row => row.FileType == "*/*");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, fallback);
            var list = OpenDropdown(dropdown);

            ClickCheckBox(list, fallback, "Artist");
            ClickCheckBox(list, fallback, "Tags");

            Assert.Equal(["Artist", "Description", "Tags"], fallback.SelectedFieldNames);
            Assert.Equal(["Artist", "Description", "Tags"],
                model.GetRequiredFieldRules().Single(rule => rule.FileType == "*/*").Fields);

            // Leaving the field closes the popup so the next focus pass starts from an unfiltered list.
            FocusMimeCell(window, "*/*");
            list = OpenDropdown(dropdown);
            ClickCheckBox(list, fallback, "Description");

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
        model.RestoreSettingCategory("required-fields", 0);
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
            Assert.Equal("full_name, Owner", dropdown.FindControl<TextBox>("InlineSearchTextBox")!.Text);

            model.ValidateRequiredFieldNames(row);
            var indicator = FindFieldNamesIndicator(dropdown);
            Assert.True(indicator.IsVisible);
            Assert.Equal(row.FieldNamesValidationMessage, AutomationProperties.GetName(indicator));
            Assert.False(string.IsNullOrEmpty(row.FieldNamesValidationMessage));

            model.ConfirmCommand.Execute(null);
            Assert.False(model.DialogAccepted);

            var list = OpenDropdown(dropdown);
            list.SelectedItem = row.FieldOptions.Single(static option => option.Label == KnownPropertyKeys.FullName);
            RaiseKey(list, Key.Enter);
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
        model.RestoreSettingCategory("required-fields", 0);
        var row = Assert.Single(model.RequiredFieldRows);
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.UpdateLayout();
            var dropdown = FindFieldDropdown(window, row);
            var indicator = FindFieldNamesIndicator(dropdown);
            Assert.False(indicator.IsVisible);

            var field = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            Assert.True(field.Focus());
            FocusMimeCell(window, "video/*");
            Dispatcher.UIThread.RunJobs();

            Assert.True(indicator.IsVisible);
            Assert.Contains("invalid", dropdown.Classes);
            Assert.Equal(row.FieldNamesValidationMessage, AutomationProperties.GetName(indicator));

            model.RestoreSettingCategory("custom-properties", 0);
            model.RestoreSettingCategory("required-fields", 0);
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
        model.RestoreSettingCategory("required-fields", 0);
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
            foreach (var (button, key) in new[] { (restore, UiKeys.ResetRequiredFields), (add, UiKeys.AddRule) })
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

    private static MultiSelectDropdown FindFieldDropdown(Window window, RequiredFieldRuleRow row) =>
        Assert.Single(window.GetVisualDescendants().OfType<MultiSelectDropdown>(),
            control => !control.IsIconPicker && ReferenceEquals(control.ItemsSource, row.FieldOptions));

    private static Border FindFieldNamesIndicator(MultiSelectDropdown dropdown) =>
        Assert.Single(Assert.IsType<Grid>(dropdown.Parent).Children.OfType<Border>(),
            border => border.Classes.Contains("grid-validation-indicator"));

    private static ListBox OpenDropdown(MultiSelectDropdown dropdown)
    {
        var popup = dropdown.FindControl<Popup>("DropdownPopup")!;
        Assert.True(dropdown.FindControl<TextBox>("InlineSearchTextBox")!.Focus());
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);
        return dropdown.FindControl<ListBox>("ItemsListBox")!;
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
    private static void ClickCheckBox(ListBox list, RequiredFieldRuleRow row, string label)
    {
        var option = row.FieldOptions.Single(candidate => candidate.Label == label);
        var container = list.GetVisualDescendants().OfType<ListBoxItem>()
            .First(item => ReferenceEquals(item.DataContext, option));
        var target = container.GetVisualDescendants().OfType<CheckBox>().First();
        Assert.True(target.IsEffectivelyVisible);

        var root = TopLevel.GetTopLevel(target)!;
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), root)
            ?? default;
        root.MouseMove(point);
        root.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        root.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}

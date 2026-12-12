using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Controls.SearchTextBox;
using Xunit;

namespace SkyCD.UI.Standalone.Tests;

public sealed class LabeledSelectTests
{
    [AvaloniaFact]
    public void PlainDropdownSelectsAndClearsAValueWhileShowingValidation()
    {
        var field = new LabeledSelect
        {
            Label = "Hidden entries",
            Tooltip = "Choose a policy",
            State = LabeledTextBoxState.Error,
            Clearable = true,
            PlaceholderText = "Choose an option",
            Options = [new("Skip hidden", 1), new("Include all", 2)]
        };
        var window = new Window { Width = 280, Height = 200, Content = field };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var editor = field.FindControl<Grid>("SelectEditor")!;
            Assert.Contains("invalid", editor.Classes);
            Assert.Equal("Choose an option", field.FindControl<TextBlock>("SelectionText")!.Text);
            var trigger = field.FindControl<ToggleButton>("DropdownButton")!;
            Assert.True(trigger.Focus());
            Press(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.True(field.FindControl<Popup>("OptionsPopup")!.IsOpen);
            Assert.False(field.FindControl<TextBox>("SearchBox")!.IsVisible);
            var row = Assert.IsType<Button>(field.FindControl<StackPanel>("OptionRows")!.Children[0]);
            row.RaiseEvent(new(Button.ClickEvent));
            Assert.Equal(1, field.SelectedValue);
            Assert.False(field.FindControl<Popup>("OptionsPopup")!.IsOpen);
            Assert.Equal("Skip hidden", field.FindControl<TextBlock>("SelectionText")!.Text);

            var clear = field.FindControl<Button>("ClearButton")!;
            Assert.True(clear.IsVisible);
            clear.RaiseEvent(new(Button.ClickEvent));
            Assert.Null(field.SelectedValue);
            Assert.False(clear.IsVisible);
            Assert.True(trigger.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SearchingKeepsSelectionsAcrossGroupsAndSupportsClearing()
    {
        var options = new ObservableCollection<SelectOption>
        {
            new("Album", "album", "Music"),
            new("Artist", "artist", "Music"),
            new("Rating", "rating", "Details")
        };
        var field = new LabeledSelect
        {
            Clearable = true,
            UseInput = true,
            Multiple = true,
            Options = options,
            SelectedValues = ["rating"]
        };
        var window = new Window { Width = 280, Height = 200, Content = field };
        window.Show();
        try
        {
            var search = Assert.IsType<SearchTextBox>(field.FindControl<TextBox>("SearchBox"));
            var popup = field.FindControl<Popup>("OptionsPopup")!;
            Assert.True(search.Focus());
            Assert.False(popup.IsOpen);
            Assert.False(search.ShowSearchIcon);
            Assert.Equal("Rating", search.PlaceholderText);

            window.KeyTextInput("ART");
            Dispatcher.UIThread.RunJobs();
            Assert.True(popup.IsOpen);
            Assert.True(search.ShowSearchIcon);
            Assert.True(search.IsFocused);
            var rows = field.FindControl<StackPanel>("OptionRows")!;
            Assert.Equal("Music", Assert.Single(GroupLabels(rows)));
            Assert.False(Assert.Single(rows.Children.OfType<CheckBox>()).IsChecked);
            Press(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.True(Assert.Single(rows.Children.OfType<CheckBox>()).IsFocused);
            Press(window, Key.Space, PhysicalKey.Space);
            Assert.Equal(new object[] { "rating", "artist" }, field.SelectedValues);
            Assert.True(Assert.Single(rows.Children.OfType<CheckBox>()).IsChecked);
            Assert.True(field.FindControl<Popup>("OptionsPopup")!.IsOpen);

            options.Add(new("Artwork", "artwork", "Details"));
            Assert.Equal(new[] { "Music", "Details" }, GroupLabels(rows));
            Assert.Equal(2, rows.Children.OfType<CheckBox>().Count());
            search.Focus();
            Press(window, Key.Escape, PhysicalKey.Escape);
            Assert.False(popup.IsOpen);
            Assert.True(search.IsFocused);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.Equal("Artist, Rating", search.PlaceholderText);

            field.FindControl<Button>("ClearButton")!.RaiseEvent(new(Button.ClickEvent));
            Assert.Empty(field.SelectedValues!);
        }
        finally
        {
            window.Close();
        }
    }

    private static string?[] GroupLabels(StackPanel rows) =>
        rows.Children.OfType<Grid>()
            .Select(row => Assert.Single(row.Children.OfType<TextBlock>()).Text)
            .ToArray();

    private static void Press(Window window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, string.Empty);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, string.Empty);
        Dispatcher.UIThread.RunJobs();
    }
}

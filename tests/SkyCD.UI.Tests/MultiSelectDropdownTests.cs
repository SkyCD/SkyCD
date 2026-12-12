using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.SearchTextBox;
using SkyCD.UI.Controls.Selectors.MultiSelectDropdown;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class MultiSelectDropdownTests
{
    [AvaloniaFact]
    public void GroupedChoicesKeepSelectionFirstAndPreserveSearchWhenToggled()
    {
        var audio = new MultiSelectOptionItem { Label = "audio/mpeg" };
        var image = new MultiSelectOptionItem { Label = "image/png", IsSelected = true };
        var dropdown = new MultiSelectDropdown { GroupSelections = true, ItemsSource = [audio, image] };
        var window = new Window { Content = dropdown };
        window.Show();

        try
        {
            var search = Assert.IsType<SearchTextBox>(dropdown.FindControl<TextBox>("InlineSearchTextBox"));
            var icon = Assert.IsAssignableFrom<Control>(search.InnerLeftContent);
            Assert.False(icon.IsVisible);
            var list = dropdown.FindControl<ListBox>("ItemsListBox")!;
            search.Focus();
            Dispatcher.UIThread.RunJobs();

            Assert.True(icon.IsVisible);
            Assert.Collection(list.Items,
                row => Assert.IsType<SelectionSectionHeader>(row),
                row => Assert.Same(image, row),
                row => Assert.IsType<SelectionSectionHeader>(row),
                row => Assert.Same(audio, row));

            search.Text = "audio";
            Dispatcher.UIThread.RunJobs();
            list.SelectedItem = audio;
            list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

            Assert.True(audio.IsSelected);
            Assert.Equal("audio", search.Text);
            Assert.Equal(2, list.ItemCount);
            Assert.Same(audio, list.Items[1]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IconChoicesHideLabelsAndRemainSearchableAccessibleAndSelectable()
    {
        var star = new MultiSelectOptionItem { Label = "Star" };
        var heart = new MultiSelectOptionItem { Label = "Heart" };
        var dropdown = new MultiSelectDropdown
        {
            IsSingleSelect = true,
            ShowItemLabels = false,
            ItemsSource = [star, heart],
            ItemPreviewTemplate = new FuncDataTemplate<string>((_, _) => new Border { Width = 16, Height = 16 })
        };
        var window = new Window { Content = dropdown };
        window.Show();

        try
        {
            var search = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            var list = dropdown.FindControl<ListBox>("ItemsListBox")!;
            search.Focus();
            search.Text = "hea";
            Dispatcher.UIThread.RunJobs();
            list.UpdateLayout();

            Assert.Same(heart, Assert.Single(list.Items));
            var choice = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Assert.Equal("Heart", AutomationProperties.GetName(choice));
            var label = Assert.Single(choice.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "Heart");
            Assert.False(label.IsVisible);

            list.SelectedIndex = 0;
            Assert.True(heart.IsSelected);
            Assert.False(star.IsSelected);
            Assert.Equal("Heart", search.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IconPickerShowsSelectedIconInFieldInsteadOfIdentifierText()
    {
        var dropdown = CreateIconPicker("Lucide:Star");
        var window = new Window { Content = dropdown };
        window.Show();

        try
        {
            Dispatcher.UIThread.RunJobs();
            var search = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            var preview = dropdown.FindControl<ContentControl>("SelectedIconPreview")!;

            Assert.True(preview.IsVisible);
            Assert.Equal("Lucide:Star", preview.Content);
            Assert.Equal(string.Empty, search.Text);
            Assert.Equal("Lucide:Star", AutomationProperties.GetName(search));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IconPickerShowsPlaceholderWhenNoIconIsSelected()
    {
        var dropdown = CreateIconPicker(selectedIconKey: null);
        var window = new Window { Content = dropdown };
        window.Show();

        try
        {
            Dispatcher.UIThread.RunJobs();
            var search = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            var preview = dropdown.FindControl<ContentControl>("SelectedIconPreview")!;

            Assert.False(preview.IsVisible);
            Assert.Null(preview.Content);
            Assert.Equal("Select icon", search.Text);
            Assert.Equal("Select icon", AutomationProperties.GetName(search));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IconPickerRemainsSearchableAndUpdatesIconWhenSelectionChanges()
    {
        var dropdown = CreateIconPicker(selectedIconKey: null);
        var window = new Window { Content = dropdown };
        window.Show();

        try
        {
            var inline = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
            var search = dropdown.FindControl<TextBox>("IconSearchTextBox")!;
            var preview = dropdown.FindControl<ContentControl>("SelectedIconPreview")!;
            var iconList = dropdown.FindControl<ListBox>("IconTilesListBox")!;
            var popup = dropdown.FindControl<Avalonia.Controls.Primitives.Popup>("DropdownPopup")!;

            Assert.True(inline.IsReadOnly);
            Assert.True(inline.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.True(popup.IsOpen);
            Assert.False(preview.IsVisible);

            search.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Down,
                KeyModifiers = KeyModifiers.None
            });
            Dispatcher.UIThread.RunJobs();
            iconList.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Enter,
                KeyModifiers = KeyModifiers.None
            });
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Lucide:Heart", dropdown.SelectedIconKey);
            Assert.False(popup.IsOpen);
            Assert.True(preview.IsVisible);
            Assert.Equal("Lucide:Heart", preview.Content);
            Assert.Equal(string.Empty, inline.Text);
            Assert.Equal("Lucide:Heart", AutomationProperties.GetName(inline));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CollapsedFieldExposesNoVisibleScrollBar()
    {
        var star = new MultiSelectOptionItem { Label = "Star" };
        var dropdowns = new[]
        {
            CreateIconPicker("Lucide:Star"),
            new MultiSelectDropdown
            {
                IsSingleSelect = false,
                ItemsSource = [star],
                PlaceholderText = "Select item types"
            }
        };

        foreach (var dropdown in dropdowns)
        {
            var window = new Window { Width = 400, Height = 400, Content = dropdown };
            window.Show();

            try
            {
                Dispatcher.UIThread.RunJobs();
                var search = dropdown.FindControl<TextBox>("InlineSearchTextBox")!;
                var popup = dropdown.FindControl<Popup>("DropdownPopup")!;
                search.UpdateLayout();

                Assert.False(popup.IsOpen);
                Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetHorizontalScrollBarVisibility(search));
                Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetVerticalScrollBarVisibility(search));
                Assert.DoesNotContain(
                    search.GetVisualDescendants().OfType<ScrollBar>(),
                    static bar => bar.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static MultiSelectDropdown CreateIconPicker(string? selectedIconKey) => new()
    {
        IsIconPicker = true,
        IconKeys = ["Lucide:Star", "Lucide:Heart"],
        SelectedIconKey = selectedIconKey,
        PlaceholderText = "Select icon",
        ItemPreviewTemplate = new FuncDataTemplate<string>((_, _) => new Border { Width = 16, Height = 16 })
    };
}

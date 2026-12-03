using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsReorderSelectionTests
{
    [AvaloniaFact]
    public void DetailsMoveKeepsTheColumnSelectedAndAllowsReversingTheMove()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SetDetailsColumns(null);
        SelectCategory(vm, "details-columns");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var list = FindList(window, vm.DetailsColumns);
            list.SelectedIndex = 2;
            var selected = vm.DetailsColumns[2];
            Assert.Same(selected, vm.SelectedDetailsColumn);

            Invoke(window, vm.MoveDetailsColumnUpCommand);

            Assert.Same(selected, vm.DetailsColumns[1]);
            Assert.Same(selected, vm.SelectedDetailsColumn);
            Assert.Same(selected, list.SelectedItem);
            Invoke(window, vm.MoveDetailsColumnDownCommand);
            Assert.Same(selected, vm.DetailsColumns[2]);
            Assert.Same(selected, list.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsDragShowsTheInsertionEdgeAndSavesTheNewOrder()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        SelectCategory(vm, "details-columns");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var list = FindList(window, vm.DetailsColumns);
            var original = vm.GetDetailsColumns().ToArray();
            var source = vm.DetailsColumns[0];
            var first = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var last = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(original.Length - 1));
            var start = RowPoint(first, window, 0.5);
            var end = RowPoint(last, window, 0.75);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Assert.True(DropMarker(last).IsVisible);
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Bottom, DropMarker(last).VerticalAlignment);
            Assert.Same(source, vm.DetailsColumns[0]);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(source, list.SelectedItem);
            Assert.Same(source, vm.DetailsColumns[^1]);
            Assert.True(source.IsVisible);
            Assert.False(source.IsRemovable);
            var saved = vm.GetDetailsColumns();
            Assert.Equal(original.Skip(1).Append(original[0]).Select(column => (column.Id, column.IsVisible, column.Width)),
                saved.Select(column => (column.Id, column.IsVisible, column.Width)));

            last = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(original.Length - 1));
            first = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            start = RowPoint(last, window, 0.5);
            end = RowPoint(first, window, 0.25);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Assert.True(DropMarker(first).IsVisible);
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Top, DropMarker(first).VerticalAlignment);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(end, MouseButton.Left);
            Assert.False(DropMarker(first).IsVisible);
            Assert.Same(source, vm.DetailsColumns[^1]);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(source, vm.DetailsColumns[0]);

            var checkbox = Assert.Single(list.ContainerFromIndex(1)!.GetVisualDescendants().OfType<CheckBox>());
            var checkboxPoint = checkbox.TranslatePoint(new Point(checkbox.Bounds.Width / 2, checkbox.Bounds.Height / 2), window)!.Value;
            var checkedBefore = checkbox.IsChecked;
            window.MouseDown(checkboxPoint, MouseButton.Left);
            window.MouseUp(checkboxPoint, MouseButton.Left);
            Assert.NotEqual(checkedBefore, checkbox.IsChecked);
            Assert.Equal(original.Select(column => column.Id), vm.GetDetailsColumns().Select(column => column.Id));
        }
        finally
        {
            window.Close();
        }
    }

    private static Point RowPoint(ListBoxItem row, Window window, double fraction) =>
        row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height * fraction), window)!.Value;

    private static Border DropMarker(ListBoxItem row) =>
        Assert.Single(row.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("column-drop-marker"));

    [AvaloniaFact]
    public void ToolbarMoveKeepsTheSeparatorSelectedAndAllowsReversingTheMove()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [Command("find"), Command("open")],
            [ToolbarItemDocument.Command("find"), ToolbarItemDocument.Separator(), ToolbarItemDocument.Command("open")]);
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
        SelectCategory(vm, "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var list = FindList(window, toolbar.SelectedItems);
            list.SelectedIndex = 1;
            var selected = toolbar.SelectedItems[1];
            Assert.True(selected.IsSeparator);
            Assert.Same(selected, toolbar.SelectedItem);

            Invoke(window, toolbar.MoveDownCommand);

            Assert.Same(selected, toolbar.SelectedItems[2]);
            Assert.Same(selected, toolbar.SelectedItem);
            Assert.Same(selected, list.SelectedItem);
            Invoke(window, toolbar.MoveUpCommand);
            Assert.Same(selected, toolbar.SelectedItems[1]);
            Assert.Same(selected, list.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    private static ToolbarCommandDescriptor Command(string id) =>
        new() { Id = id, Label = id, Category = "Catalog", Command = new RelayCommand(() => { }) };

    private static void SelectCategory(OptionsDialogViewModel vm, string id) =>
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == id);

    private static ListBox FindList(Window window, object items) =>
        Assert.Single(window.GetVisualDescendants().OfType<ListBox>(), list => ReferenceEquals(list.ItemsSource, items));

    private static void Invoke(Window window, ICommand command)
    {
        var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), candidate => candidate.Command == command);
        Assert.True(button.IsEffectivelyEnabled);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetProvider<IInvokeProvider>()).Invoke();
        Dispatcher.UIThread.RunJobs();
    }
}

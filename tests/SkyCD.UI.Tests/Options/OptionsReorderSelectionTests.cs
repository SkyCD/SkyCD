using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;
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
            list.SelectedIndex = 0;
            var selected = vm.DetailsColumns[2];
            Assert.NotSame(selected, vm.SelectedDetailsColumn);
            var first = vm.DetailsColumns[0];
            var last = vm.DetailsColumns[^1];
            Assert.False(FindButton(window, vm.MoveDetailsColumnUpCommand, first).IsEffectivelyEnabled);
            Assert.False(FindButton(window, vm.MoveDetailsColumnDownCommand, last).IsEffectivelyEnabled);

            Invoke(window, vm.MoveDetailsColumnUpCommand, selected);

            Assert.Same(selected, vm.DetailsColumns[1]);
            Assert.Same(selected, vm.SelectedDetailsColumn);
            Assert.Same(selected, list.SelectedItem);
            Invoke(window, vm.MoveDetailsColumnDownCommand, selected);
            Assert.Same(selected, vm.DetailsColumns[2]);
            Assert.Same(selected, list.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsDragAppliesTheNewOrderOnlyOnReleaseAndSupportsCancellation()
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
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(end, MouseButton.Left);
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

    [AvaloniaFact]
    public void DetailsGridCanDisableReorderingWithoutChangingTheOrder()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SetDetailsColumns(null);
        SelectCategory(vm, "details-columns");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var grid = window.FindControl<SkyCD.UI.Controls.Grids.SkyGrid>("DetailsColumnsList")!;
            Assert.True(grid.CanReorderRows);
            grid.CanReorderRows = false;
            var original = vm.DetailsColumns.ToArray();
            var first = Assert.IsType<ListBoxItem>(grid.ContainerFromIndex(0));
            var last = Assert.IsType<ListBoxItem>(grid.ContainerFromIndex(original.Length - 1));
            var start = RowPoint(first, window, 0.5);
            var end = RowPoint(last, window, 0.75);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);

            Assert.Equal(original, vm.DetailsColumns);
        }
        finally
        {
            window.Close();
        }
    }

    private static Point RowPoint(ListBoxItem row, Window window, double fraction) =>
        row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height * fraction), window)!.Value;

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
            var configurator = window.FindControl<ToolbarConfigurator>("ToolbarEditor")!;
            var list = configurator.FindControl<ListBox>("ConfiguredList")!;
            list.SelectedIndex = 1;
            var selected = toolbar.ConfiguredButtons[1];
            Assert.True(selected.IsSeparator);

            InvokeButton(configurator.FindControl<Button>("MoveDownButton")!);

            Assert.Same(selected, toolbar.ConfiguredButtons[2]);
            Assert.Same(selected, list.SelectedItem);
            InvokeButton(configurator.FindControl<Button>("MoveUpButton")!);
            Assert.Same(selected, toolbar.ConfiguredButtons[1]);
            Assert.Same(selected, list.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToolbarDragInsertsMovesRemovesAndSavesTheLayout()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [Command("find"), Command("open"), Command("refresh")],
            [ToolbarItemDocument.Command("find"), ToolbarItemDocument.Separator()]);
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
        SelectCategory(vm, "toolbar");
        ToolbarLayoutAppliedEventArgs? saved = null;
        vm.ToolbarLayoutApplied += (_, args) => saved = args;
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var configurator = window.FindControl<ToolbarConfigurator>("ToolbarEditor")!;
            var commands = configurator.FindControl<ListBox>("AvailableList")!;
            var layout = configurator.FindControl<ListBox>("ConfiguredList")!;
            var insertion = configurator.FindControl<Border>("InsertionMarker")!;
            var removal = configurator.FindControl<Border>("RemovalMarker")!;
            var open = ListRowPoint(commands, 1, window, 0.5);
            var beforeFirst = ListRowPoint(layout, 0, window, 0.25);

            window.MouseDown(open, MouseButton.Left);
            window.MouseMove(beforeFirst, RawInputModifiers.LeftMouseButton);
            Assert.True(insertion.IsVisible);
            Assert.Equal(2, toolbar.ConfiguredButtons.Count);
            window.MouseUp(beforeFirst, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("open", toolbar.ConfiguredButtons[0].Id);
            Assert.Equal(3, toolbar.AvailableButtons.Count);
            Assert.True(toolbar.AvailableButtons[1].IsInToolbar);
            Assert.False(insertion.IsVisible);

            var afterLast = ListRowPoint(layout, 2, window, 0.75);
            window.MouseDown(ListRowPoint(layout, 0, window, 0.5), MouseButton.Left);
            window.MouseMove(afterLast, RawInputModifiers.LeftMouseButton);
            Assert.True(insertion.IsVisible);
            window.MouseUp(afterLast, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("open", toolbar.ConfiguredButtons[^1].Id);
            Assert.Same(toolbar.ConfiguredButtons[^1], layout.SelectedItem);

            var find = ListRowPoint(layout, 0, window, 0.5);
            window.MouseDown(find, MouseButton.Left);
            window.MouseMove(open, RawInputModifiers.LeftMouseButton);
            Assert.True(removal.IsVisible);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(open, MouseButton.Left);
            Assert.False(removal.IsVisible);
            Assert.Equal("find", toolbar.ConfiguredButtons[0].Id);

            var outside = new Point((open.X + find.X) / 2, find.Y);
            window.MouseDown(find, MouseButton.Left);
            window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            window.MouseUp(outside, MouseButton.Left);
            Assert.Equal("find", toolbar.ConfiguredButtons[0].Id);

            window.MouseDown(find, MouseButton.Left);
            window.MouseMove(open, RawInputModifiers.LeftMouseButton);
            Assert.True(removal.IsVisible);
            window.MouseUp(open, MouseButton.Left);
            Assert.False(removal.IsVisible);
            Assert.False(toolbar.AvailableButtons[0].IsInToolbar);
            Assert.True(toolbar.ConfiguredButtons[0].IsSeparator);

            vm.ConfirmCommand.Execute(null);
            Assert.Collection(Assert.IsType<ToolbarLayoutAppliedEventArgs>(saved).Layouts["main"],
                item => Assert.Equal(ToolbarItemDocument.SeparatorKind, item.Kind),
                item => Assert.Equal("open", item.CommandId));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToolbarRejectsADropFromThePreviouslySelectedToolbar()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var main = new ToolbarCustomizationTarget("main", "Main",
            new ToolbarCustomizationViewModel([Command("open")], [ToolbarItemDocument.Separator()]));
        var other = new ToolbarCustomizationTarget("other", "Other",
            new ToolbarCustomizationViewModel([Command("find")], [ToolbarItemDocument.Command("find")]));
        vm.SetToolbarCustomization([main, other], main.Id);
        SelectCategory(vm, "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var configurator = window.FindControl<ToolbarConfigurator>("ToolbarEditor")!;
            var commands = configurator.FindControl<ListBox>("AvailableList")!;
            var layout = configurator.FindControl<ListBox>("ConfiguredList")!;
            var start = ListRowPoint(commands, 0, window, 0.5);
            var end = ListRowPoint(layout, 0, window, 0.75);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Assert.True(configurator.FindControl<Border>("InsertionMarker")!.IsVisible);

            vm.SelectedToolbarTarget = other;
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(ListRowPoint(layout, 0, window, 0.75), MouseButton.Left);

            Assert.True(Assert.Single(main.Editor.ConfiguredButtons).IsSeparator);
            Assert.Same(Assert.Single(other.Editor.ConfiguredButtons), Assert.Single(configurator.ConfiguredButtons));
            Assert.Equal("find", other.Editor.ConfiguredButtons[0].Id);
            Assert.False(configurator.FindControl<Border>("DragPreview")!.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    private static Point ListRowPoint(ListBox list, int index, Window window, double fraction) =>
        RowPoint(Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index)), window, fraction);

    private static ToolbarConfiguratorItem Command(string id) =>
        new() { Id = id, Label = id, Category = "Catalog" };

    private static void SelectCategory(OptionsDialogViewModel vm, string id) =>
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == id);

    private static ListBox FindList(Window window, object items) =>
        Assert.Single(window.GetVisualDescendants().OfType<ListBox>(), list => ReferenceEquals(list.ItemsSource, items));

    private static Button FindButton(Window window, ICommand command, object? parameter) =>
        Assert.Single(window.GetVisualDescendants().OfType<Button>(),
            candidate => candidate.Command == command && ReferenceEquals(candidate.CommandParameter, parameter));

    private static void Invoke(Window window, ICommand command, object? parameter = null) =>
        InvokeButton(FindButton(window, command, parameter));

    private static void InvokeButton(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetProvider<IInvokeProvider>()).Invoke();
        Dispatcher.UIThread.RunJobs();
    }
}

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsDragPreviewTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToolbarPreviewFollowsCrossListAndReorderDrags(bool dark)
    {
        const string label = "Durchsuchbare Katalogeinträge anzeigen";
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [new ToolbarCommandDescriptor { Id = "search", Label = label, Category = "Catalog", Command = new RelayCommand(() => { }) }],
            [ToolbarItemDocument.Separator()]);
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
        var window = ShowOptions(vm, "toolbar", dark);
        try
        {
            var configurator = window.FindControl<ToolbarConfigurator>("ToolbarEditor")!;
            var commands = configurator.FindControl<ListBox>("AvailableList")!;
            var layout = configurator.FindControl<ListBox>("ConfiguredList")!;
            var marker = configurator.FindControl<Border>("InsertionMarker")!;
            var start = RowPoint(commands, 0, 0.5);
            var drop = RowPoint(layout, 0, 0.75);

            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, start + new Vector(1, 0));
            Assert.False(ToolbarPreview(configurator).IsVisible);
            MovePointer(window, drop);
            AssertToolbarPreview(configurator, commands, label);
            Assert.True(marker.IsVisible);
            window.MouseUp(drop, MouseButton.Left);
            Assert.False(ToolbarPreview(configurator).IsVisible);
            Assert.Equal("search", toolbar.ConfiguredButtons[1].Id);
            Dispatcher.UIThread.RunJobs();

            var separator = toolbar.ConfiguredButtons[0];
            start = RowPoint(layout, 0, 0.5);
            drop = RowPoint(layout, 1, 0.75);
            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            AssertToolbarPreview(configurator, layout, separator.Label);
            Assert.True(marker.IsVisible);
            window.MouseUp(drop, MouseButton.Left);
            Assert.Same(separator, toolbar.ConfiguredButtons[1]);
            Dispatcher.UIThread.RunJobs();

            start = RowPoint(layout, 0, 0.5);
            drop = RowPoint(commands, 0, 0.5);
            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            AssertToolbarPreview(configurator, layout, label);
            Assert.True(configurator.FindControl<Border>("RemovalMarker")!.IsVisible);
            window.MouseUp(drop, MouseButton.Left);
            Assert.False(ToolbarPreview(configurator).IsVisible);
            Assert.Same(separator, Assert.Single(toolbar.ConfiguredButtons));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetailsPreviewSupportsReorderAndEscape(bool dark)
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SetDetailsColumns(null);
        var window = ShowOptions(vm, "details-columns", dark);
        try
        {
            var list = window.FindControl<ListBox>("DetailsColumnsList")!;
            var column = vm.DetailsColumns[0];
            var start = RowPoint(list, 0, 0.5);
            var drop = RowPoint(list, 2, 0.75);
            var dropRow = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(2));

            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            AssertPreview(window, list, column.Header);
            Assert.Contains("drop-after", dropRow.Classes);
            window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);
            window.MouseUp(drop, MouseButton.Left);
            Assert.False(Preview(window).IsVisible);
            Assert.DoesNotContain("drop-after", dropRow.Classes);
            Assert.Same(column, vm.DetailsColumns[0]);

            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            AssertPreview(window, list, column.Header);
            window.MouseUp(drop, MouseButton.Left);
            Assert.False(Preview(window).IsVisible);
            Assert.Same(column, vm.DetailsColumns[2]);
        }
        finally
        {
            window.Close();
        }
    }

    private static OptionsWindow ShowOptions(OptionsDialogViewModel vm, string categoryId, bool dark)
    {
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == categoryId);
        var window = new OptionsWindow
        {
            DataContext = vm,
            Width = 700,
            Height = 460,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point RowPoint(ListBox list, int index, double heightFraction)
    {
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index));
        return row.TranslatePoint(new Point(Math.Min(row.Bounds.Width, list.Bounds.Width) / 2, row.Bounds.Height * heightFraction), TopLevel.GetTopLevel(list)!)!.Value;
    }

    private static void MovePointer(Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
    }

    private static Border Preview(Window window) => window.FindControl<Border>("SettingsDragPreview")!;

    private static Border ToolbarPreview(ToolbarConfigurator configurator) =>
        configurator.FindControl<Border>("DragPreview")!;

    private static void AssertToolbarPreview(ToolbarConfigurator configurator, ListBox source, string label)
    {
        var preview = ToolbarPreview(configurator);
        Assert.True(preview.IsEffectivelyVisible);
        Assert.Equal(source.Bounds.Width, preview.Bounds.Width);
        Assert.Equal(label, configurator.FindControl<TextBlock>("DragPreviewLabel")!.Text);
        Assert.NotNull(preview.Background);
        Assert.NotNull(preview.BorderBrush);
        Assert.False(configurator.FindControl<Canvas>("DragOverlay")!.IsHitTestVisible);
    }

    private static void AssertPreview(Window window, ListBox source, string label)
    {
        var preview = Preview(window);
        Assert.True(preview.IsEffectivelyVisible);
        Assert.Equal(source.Bounds.Width, preview.Bounds.Width);
        Assert.Equal(label, window.FindControl<TextBlock>("SettingsDragPreviewLabel")!.Text);
        Assert.NotNull(preview.Background);
        Assert.NotNull(preview.BorderBrush);
        Assert.False(window.FindControl<Canvas>("SettingsDragOverlay")!.IsHitTestVisible);
    }
}

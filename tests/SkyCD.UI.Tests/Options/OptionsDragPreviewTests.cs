using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            var overlay = Assert.Single(AdornerLayer.GetAdornerLayer(list)!.Children.OfType<Canvas>());
            Assert.False(overlay.IsHitTestVisible);
            Assert.Equal(2, overlay.Children.OfType<Border>().Count());
            Assert.Null(window.FindControl<Border>("SettingsDragPreview"));
            window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);
            window.MouseUp(drop, MouseButton.Left);
            Assert.Empty(AdornerLayer.GetAdornerLayer(list)!.Children.OfType<Canvas>());
            Assert.Same(column, vm.DetailsColumns[0]);

            window.MouseDown(start, MouseButton.Left);
            MovePointer(window, drop);
            Assert.Null(window.FindControl<Border>("SettingsDragPreview"));
            window.MouseUp(drop, MouseButton.Left);
            Assert.Empty(AdornerLayer.GetAdornerLayer(list)!.Children.OfType<Canvas>());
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

}

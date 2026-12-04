using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private const double ToolbarDragThreshold = 4;
    private IPointer? toolbarDragPointer;
    private Point toolbarDragStart;
    private ToolbarCustomizationViewModel? toolbarDragEditor;
    private ToolbarCommandChoiceViewModel? draggedToolbarCommand;
    private ToolbarEntryViewModel? draggedToolbarEntry;

    private void InitializeToolbarDrag()
    {
        ToolbarCommandsList.AddHandler(PointerPressedEvent, OnToolbarPointerPressed, RoutingStrategies.Tunnel);
        ToolbarLayoutList.AddHandler(PointerPressedEvent, OnToolbarPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnToolbarPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnToolbarPointerReleased, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) =>
        {
            if (ReferenceEquals(toolbarDragPointer, e.Pointer))
            {
                EndToolbarDrag();
            }
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && toolbarDragPointer?.Captured == this)
            {
                EndToolbarDrag();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => EndToolbarDrag();
    }

    private void OnToolbarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Visual source ||
            source.FindAncestorOfType<Button>(includeSelf: true) is not null ||
            DataContext is not OptionsDialogViewModel { Toolbar: { } toolbar })
        {
            return;
        }

        var item = source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext;
        draggedToolbarCommand = item as ToolbarCommandChoiceViewModel;
        draggedToolbarEntry = item as ToolbarEntryViewModel;
        if (draggedToolbarCommand is not { IsInToolbar: false } && draggedToolbarEntry is null)
        {
            return;
        }

        toolbarDragEditor = toolbar;
        toolbarDragPointer = e.Pointer;
        toolbarDragStart = e.GetPosition(this);
    }

    private void OnToolbarPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(toolbarDragPointer, e.Pointer))
        {
            return;
        }

        if (e.Pointer.Captured != this)
        {
            var delta = e.GetPosition(this) - toolbarDragStart;
            if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < ToolbarDragThreshold)
            {
                return;
            }

            e.Pointer.Capture(this);
            ShowSettingsDragPreview(
                draggedToolbarEntry is null ? ToolbarCommandsList.Bounds.Width : ToolbarLayoutList.Bounds.Width,
                draggedToolbarEntry?.Label ?? draggedToolbarCommand?.Label ?? string.Empty,
                draggedToolbarEntry?.IconPath ?? draggedToolbarCommand?.IconPath);
        }

        MoveSettingsDragPreview(e);
        var drop = GetToolbarDrop(e);
        ToolbarRemovalMarker.IsVisible = drop is { Remove: true };
        ToolbarInsertionMarker.IsVisible = drop is { Remove: false };
        if (drop is { Remove: false } insertion)
        {
            var bounds = ToolbarLayoutList.Bounds;
            var height = ToolbarInsertionMarker.Height;
            ToolbarInsertionMarker.Width = bounds.Width;
            Canvas.SetTop(ToolbarInsertionMarker, Math.Clamp(insertion.Edge - height / 2, 0, Math.Max(0, bounds.Height - height)));
        }

        e.Handled = true;
    }

    private void OnToolbarPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(toolbarDragPointer, e.Pointer) || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var wasDragging = e.Pointer.Captured == this;
        if (wasDragging && GetToolbarDrop(e) is { } drop && toolbarDragEditor is { } toolbar)
        {
            if (drop.Remove && draggedToolbarEntry is { } removed)
            {
                toolbar.RemoveEntry(removed);
            }
            else if (draggedToolbarEntry is { } moved)
            {
                toolbar.MoveEntry(moved, drop.Index);
            }
            else if (draggedToolbarCommand is { } command)
            {
                toolbar.InsertCommand(command, drop.Index);
            }
        }

        EndToolbarDrag();
        e.Handled = wasDragging;
    }

    private (bool Remove, int Index, double Edge)? GetToolbarDrop(PointerEventArgs e)
    {
        if (DataContext is not OptionsDialogViewModel { ShowToolbarSection: true, Toolbar: { } toolbar } ||
            !ReferenceEquals(toolbar, toolbarDragEditor))
        {
            return null;
        }

        var sourceIndex = draggedToolbarEntry is { } entry ? toolbar.SelectedItems.IndexOf(entry) : -1;
        if (sourceIndex >= 0 && HitToolbarList(ToolbarCommandsList, e) is not null)
        {
            return (true, -1, 0);
        }

        if ((sourceIndex < 0 && draggedToolbarCommand is not { IsInToolbar: false }) ||
            HitToolbarList(ToolbarLayoutList, e) is not { } hit)
        {
            return null;
        }

        var row = hit.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var index = toolbar.SelectedItems.Count;
        var edge = 0d;
        if (row is not null && ToolbarLayoutList.IndexFromContainer(row) is var rowIndex && rowIndex >= 0)
        {
            var after = e.GetPosition(row).Y >= row.Bounds.Height / 2;
            index = rowIndex + (after ? 1 : 0);
            edge = GetToolbarRowEdge(row, after);
        }
        else if (index > 0 && ToolbarLayoutList.ContainerFromIndex(index - 1) is ListBoxItem last)
        {
            edge = GetToolbarRowEdge(last, after: true);
        }
        else if (index > 0)
        {
            return null;
        }

        // Moving an existing entry shifts insertion points after it one slot to the left.
        if (sourceIndex >= 0 && index > sourceIndex)
        {
            index--;
        }

        return index == sourceIndex ? null : (false, index, edge);
    }

    private static Visual? HitToolbarList(ListBox list, PointerEventArgs e)
    {
        var position = e.GetPosition(list);
        return new Rect(list.Bounds.Size).Contains(position) &&
            list.InputHitTest(position) is Visual hit &&
            hit.FindAncestorOfType<ScrollBar>(includeSelf: true) is null
            ? hit
            : null;
    }

    private double GetToolbarRowEdge(ListBoxItem row, bool after) =>
        row.TranslatePoint(new Point(0, after ? row.Bounds.Height : 0), ToolbarLayoutList)?.Y ?? 0;

    private void EndToolbarDrag()
    {
        var pointer = toolbarDragPointer;
        toolbarDragPointer = null;
        toolbarDragEditor = null;
        draggedToolbarCommand = null;
        draggedToolbarEntry = null;
        ToolbarRemovalMarker.IsVisible = false;
        HideSettingsDragPreview();
        ToolbarInsertionMarker.IsVisible = false;
        if (pointer?.Captured == this)
        {
            pointer.Capture(null);
        }
    }
}

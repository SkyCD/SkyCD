using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private const double DetailsColumnDragThreshold = 4;
    private IPointer? detailsColumnDragPointer;
    private DetailsColumnOptionItemViewModel? draggedDetailsColumn;
    private double detailsColumnDragStartY;
    private ListBoxItem? detailsColumnDropRow;

    private void InitializeDetailsColumnDrag()
    {
        DetailsColumnsList.AddHandler(PointerPressedEvent, OnDetailsColumnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnDetailsColumnPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnDetailsColumnPointerReleased, RoutingStrategies.Tunnel);
        DetailsColumnsList.PointerCaptureLost += (_, e) =>
        {
            if (ReferenceEquals(detailsColumnDragPointer, e.Pointer))
            {
                EndDetailsColumnDrag();
            }
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && detailsColumnDragPointer?.Captured == DetailsColumnsList)
            {
                EndDetailsColumnDrag();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => EndDetailsColumnDrag();
    }

    private void OnDetailsColumnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(DetailsColumnsList).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Visual source ||
            source.FindAncestorOfType<Button>(includeSelf: true) is not null ||
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not DetailsColumnOptionItemViewModel item)
        {
            return;
        }

        detailsColumnDragPointer = e.Pointer;
        draggedDetailsColumn = item;
        detailsColumnDragStartY = e.GetPosition(DetailsColumnsList).Y;
    }

    private void OnDetailsColumnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(detailsColumnDragPointer, e.Pointer))
        {
            return;
        }

        if (e.Pointer.Captured != DetailsColumnsList)
        {
            if (Math.Abs(e.GetPosition(DetailsColumnsList).Y - detailsColumnDragStartY) < DetailsColumnDragThreshold)
            {
                return;
            }

            e.Pointer.Capture(DetailsColumnsList);
            ShowSettingsDragPreview(DetailsColumnsList.Bounds.Width, draggedDetailsColumn!.Header);
        }

        MoveSettingsDragPreview(e);
        ClearDetailsColumnDropMarker();
        if (GetDetailsColumnDrop(e) is { } drop)
        {
            detailsColumnDropRow = drop.Row;
            drop.Row.Classes.Add(drop.After ? "drop-after" : "drop-before");
        }

        e.Handled = true;
    }

    private void OnDetailsColumnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(detailsColumnDragPointer, e.Pointer) || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var wasDragging = e.Pointer.Captured == DetailsColumnsList;
        var moved = draggedDetailsColumn;
        var drop = wasDragging ? GetDetailsColumnDrop(e) : null;
        EndDetailsColumnDrag();
        if (drop is { } target && moved is not null && DataContext is OptionsDialogViewModel vm)
        {
            vm.MoveDetailsColumn(moved, target.Index);
        }

        e.Handled = wasDragging;
    }

    private (ListBoxItem Row, bool After, int Index)? GetDetailsColumnDrop(PointerEventArgs e)
    {
        var position = e.GetPosition(DetailsColumnsList);
        if (!new Rect(DetailsColumnsList.Bounds.Size).Contains(position) ||
            DetailsColumnsList.InputHitTest(position) is not Visual hit ||
            hit.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } row ||
            DataContext is not OptionsDialogViewModel vm ||
            draggedDetailsColumn is not { } moved)
        {
            return null;
        }

        var sourceIndex = vm.DetailsColumns.IndexOf(moved);
        var rowIndex = DetailsColumnsList.IndexFromContainer(row);
        if (sourceIndex < 0 || rowIndex < 0)
        {
            return null;
        }

        var after = e.GetPosition(row).Y >= row.Bounds.Height / 2;
        var insertionIndex = rowIndex + (after ? 1 : 0);
        // Removing the source shifts every insertion point after it one slot to the left.
        var targetIndex = insertionIndex > sourceIndex ? insertionIndex - 1 : insertionIndex;
        return targetIndex == sourceIndex ? null : (row, after, targetIndex);
    }

    private void EndDetailsColumnDrag()
    {
        var pointer = detailsColumnDragPointer;
        detailsColumnDragPointer = null;
        draggedDetailsColumn = null;
        HideSettingsDragPreview();
        ClearDetailsColumnDropMarker();
        if (pointer?.Captured == DetailsColumnsList)
        {
            pointer.Capture(null);
        }
    }

    private void ClearDetailsColumnDropMarker()
    {
        detailsColumnDropRow?.Classes.Remove("drop-before");
        detailsColumnDropRow?.Classes.Remove("drop-after");
        detailsColumnDropRow = null;
    }
}

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Toolbars;

public partial class ClassicToolbar
{
    private const double DragThreshold = 4;
    private readonly TranslateTransform dragTransform = new();
    private IPointer? dragPointer;
    private Point dragStart;
    private Point gripOffset;
    private ToolbarDockPanel? sourceDock;
    private IDisposable? dragTranslation;
    private IDisposable? toolbarLayer;
    private IDisposable? dockLayer;

    public ToolbarDockPanel? TopDock { get; set; }
    public ToolbarDockPanel? BottomDock { get; set; }

    public int DockRow { get; set; }
    public double DockOffset { get; set; }

    public event Action<ClassicToolbar, ToolbarDockPanel, ClassicToolbar?>? DockDropped;

    private void InitializeDockDrag()
    {
        DragHandle.PointerPressed += OnGripPressed;
        DragHandle.PointerMoved += OnGripMoved;
        DragHandle.PointerReleased += OnGripReleased;
        DragHandle.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == dragPointer)
            {
                EndDockDrag();
            }
        };
        DetachedFromVisualTree += (_, _) => EndDockDrag();
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (dragPointer is not null || Parent is not ToolbarDockPanel dock
            || (dock != TopDock && dock != BottomDock) || TopLevel.GetTopLevel(this) is not { } root
            || e.GetCurrentPoint(root).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        dragStart = e.GetPosition(root);
        gripOffset = e.GetPosition(this);
        sourceDock = dock;
        dragPointer = e.Pointer;
        e.Pointer.Capture(DragHandle);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != dragPointer || sourceDock is not { } dock || TopLevel.GetTopLevel(this) is not { } root)
        {
            return;
        }

        var position = e.GetPosition(root);
        var offset = position - dragStart;
        if (dragTranslation is null && Math.Abs(offset.X) < DragThreshold && Math.Abs(offset.Y) < DragThreshold)
        {
            return;
        }

        if (dragTranslation is null)
        {
            dragTranslation = SetValue(RenderTransformProperty, dragTransform, BindingPriority.Animation);
            toolbarLayer = SetValue(ZIndexProperty, int.MaxValue, BindingPriority.Animation);
            dockLayer = dock.SetValue(ZIndexProperty, int.MaxValue, BindingPriority.Animation);
        }

        dragTransform.X = offset.X;
        dragTransform.Y = offset.Y;
        if (GetDropTarget(root, position) is { } target
            && dock.TranslatePoint(Bounds.Position, root) is { } origin
            && target.Dock.TranslatePoint(default, root) is { } destination)
        {
            var (slot, height) = target.Dock.Preview(this, target.Index, target.Row, target.Offset);
            var bottomShift = target.Dock == BottomDock ? target.Dock.Bounds.Height - height : 0;
            dragTransform.X = destination.X + slot.X - origin.X;
            dragTransform.Y = destination.Y + slot.Y + bottomShift - origin.Y;
        }

        e.Handled = true;
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != dragPointer || TopLevel.GetTopLevel(this) is not { } root
            || e.GetCurrentPoint(root).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
        {
            return;
        }

        var source = sourceDock;
        var target = dragTranslation is null ? null : GetDropTarget(root, e.GetPosition(root));
        EndDockDrag();
        e.Handled = true;

        if (source is null || target is not { } drop)
        {
            return;
        }

        var sourceIndex = source.Children.IndexOf(this);
        if (source == drop.Dock && sourceIndex == drop.Index && DockRow == drop.Row && DockOffset == drop.Offset)
        {
            return;
        }

        DockRow = drop.Row;
        DockOffset = drop.Offset;
        if (source != drop.Dock || sourceIndex != drop.Index)
        {
            source.Children.RemoveAt(sourceIndex);
            drop.Dock.Children.Insert(drop.Index, this);
        }

        drop.Dock.InvalidateMeasure();
        DockDropped?.Invoke(this, drop.Dock, drop.Before);
    }

    private (ToolbarDockPanel Dock, int Index, ClassicToolbar? Before, int Row, double Offset)?
        GetDropTarget(TopLevel root, Point position)
    {
        if (!new Rect(root.Bounds.Size).Contains(position)
            || TopDock is not { } top || BottomDock is not { } bottom
            || top.TranslatePoint(default, root) is not { } topOrigin
            || bottom.TranslatePoint(default, root) is not { } bottomOrigin)
        {
            return null;
        }

        var dock = position.Y < (topOrigin.Y + top.Bounds.Height + bottomOrigin.Y) / 2 ? top : bottom;
        if (root.TranslatePoint(position, dock) is not { } local)
        {
            return null;
        }

        var peers = dock.Children.OfType<ClassicToolbar>().Where(toolbar => toolbar != this).ToList();
        // Keep the bottom dock reachable above its first row and when the dock is empty.
        var rowSlots = dock.Slots.Where(item => local.Y < item.Slot.Bottom)
            .GroupBy(item => item.Slot.Top).FirstOrDefault();
        ClassicToolbar? before = null;
        int row;
        if (rowSlots is null)
        {
            row = peers.Count == 0 ? 0 : Math.Min(peers.Max(toolbar => toolbar.DockRow), int.MaxValue - 1) + 1;
        }
        else
        {
            var lastInRow = rowSlots.Last().Toolbar;
            row = lastInRow.DockRow;
            before = rowSlots.FirstOrDefault(item => item.Toolbar != this && local.X < item.Slot.Center.X).Toolbar;
            if (before is null)
            {
                before = dock.Slots.SkipWhile(item => item.Toolbar != lastInRow).Skip(1)
                    .FirstOrDefault(item => item.Toolbar != this).Toolbar;
            }
        }

        var index = before is null ? peers.Count : peers.IndexOf(before);
        var offset = Math.Clamp(local.X - gripOffset.X, 0, Math.Max(0, dock.Bounds.Width - DesiredSize.Width));
        return (dock, index, before, row, offset);
    }

    private void EndDockDrag()
    {
        var pointer = dragPointer;
        dragPointer = null;
        sourceDock = null;
        dragTranslation?.Dispose();
        toolbarLayer?.Dispose();
        dockLayer?.Dispose();
        dragTranslation = toolbarLayer = dockLayer = null;
        if (pointer?.Captured == DragHandle)
        {
            pointer.Capture(null);
        }
    }
}

using System;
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
    private WrapPanel? sourceDock;
    private IDisposable? dragTranslation;
    private IDisposable? toolbarLayer;
    private IDisposable? dockLayer;

    public WrapPanel? TopDock { get; set; }
    public WrapPanel? BottomDock { get; set; }

    public event Action<ClassicToolbar, WrapPanel, ClassicToolbar?>? DockDropped;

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
        if (dragPointer is not null || Parent is not WrapPanel dock
            || (dock != TopDock && dock != BottomDock) || TopLevel.GetTopLevel(this) is not { } root
            || e.GetCurrentPoint(root).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        dragStart = e.GetPosition(root);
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
            var rowTop = destination.Y + target.RowTop;
            if (Math.Abs(origin.Y + offset.Y - rowTop) <= Bounds.Height / 2)
            {
                dragTransform.Y = rowTop - origin.Y;
            }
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
        var destinationIndex = drop.Before is null ? drop.Dock.Children.Count : drop.Dock.Children.IndexOf(drop.Before);
        if (source == drop.Dock && sourceIndex < destinationIndex)
        {
            destinationIndex--;
        }

        if (source == drop.Dock && sourceIndex == destinationIndex)
        {
            return;
        }

        source.Children.RemoveAt(sourceIndex);
        drop.Dock.Children.Insert(destinationIndex, this);
        DockDropped?.Invoke(this, drop.Dock, drop.Before);
    }

    private (WrapPanel Dock, ClassicToolbar? Before, double RowTop)? GetDropTarget(TopLevel root, Point position)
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

        // Use the nearest occupied row for preview, including drops after its last toolbar.
        double? rowTop = null;
        foreach (var child in dock.Children)
        {
            if (child is not ClassicToolbar toolbar || toolbar == this)
            {
                continue;
            }

            if (local.Y < toolbar.Bounds.Top)
            {
                return (dock, toolbar, rowTop ?? toolbar.Bounds.Top);
            }

            if (local.Y < toolbar.Bounds.Bottom && local.X < toolbar.Bounds.Center.X)
            {
                return (dock, toolbar, toolbar.Bounds.Top);
            }

            rowTop = toolbar.Bounds.Top;
        }

        return (dock, null, rowTop ?? (dock == bottom && dock.Children.Count == 0 ? -Bounds.Height : 0));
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

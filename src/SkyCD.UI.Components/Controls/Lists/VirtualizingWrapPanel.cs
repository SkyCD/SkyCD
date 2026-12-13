using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Lists;

/// <summary>Wraps uniform cells and realizes only the visible lines and their immediate neighbors.</summary>
public sealed class VirtualizingWrapPanel : VirtualizingPanel
{
    private readonly SortedDictionary<int, Control> realized = new();
    private Rect viewport;
    private Size cell;
    private int lineCapacity = 1;
    private int bringingIntoView = -1;

    public static readonly StyledProperty<Orientation> OrientationProperty =
        StackPanel.OrientationProperty.AddOwner<VirtualizingWrapPanel>();

    static VirtualizingWrapPanel()
    {
        AffectsMeasure<VirtualizingWrapPanel>(OrientationProperty);
    }

    public VirtualizingWrapPanel()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            if (viewport != e.EffectiveViewport)
            {
                viewport = e.EffectiveViewport;
                InvalidateMeasure();
            }
        };
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    private bool WrapsHorizontally => Orientation == Orientation.Horizontal;
    private double LineSize => WrapsHorizontally ? cell.Height : cell.Width;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Items.Count == 0)
        {
            return default;
        }

        // Every browser template has a uniform outer size within its mode.
        var sample = Realize(realized.Count == 0 ? 0 : realized.First().Key);
        sample.Measure(Size.Infinity);
        cell = new Size(Math.Max(1, sample.DesiredSize.Width), Math.Max(1, sample.DesiredSize.Height));
        var crossSize = WrapsHorizontally ? availableSize.Width : availableSize.Height;
        var cellCrossSize = WrapsHorizontally ? cell.Width : cell.Height;
        lineCapacity = double.IsFinite(crossSize)
            ? (int)Math.Clamp(Math.Floor(crossSize / cellCrossSize), 1, Items.Count)
            : 1;

        var lines = (Items.Count - 1) / lineCapacity + 1;
        var start = WrapsHorizontally ? viewport.Top : viewport.Left;
        var end = WrapsHorizontally ? viewport.Bottom : viewport.Right;
        var firstLine = (int)Math.Clamp(Math.Floor(start / LineSize) - 1, 0, lines - 1);
        var lastLine = (int)Math.Clamp(Math.Ceiling(end / LineSize), firstLine, lines - 1);
        var first = firstLine * lineCapacity;
        var endExclusive = Math.Min(Items.Count, (lastLine + 1) * lineCapacity);

        foreach (var pair in realized.ToArray())
        {
            if ((pair.Key < first || pair.Key >= endExclusive) &&
                pair.Key != bringingIntoView && !pair.Value.IsKeyboardFocusWithin)
            {
                Unrealize(pair.Key);
            }
        }

        for (var index = first; index < endExclusive; index++)
        {
            Realize(index).Measure(cell);
        }

        var crossExtent = lineCapacity * cellCrossSize;
        var scrollExtent = lines * LineSize;
        return WrapsHorizontally ? new Size(crossExtent, scrollExtent) : new Size(scrollExtent, crossExtent);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, control) in realized)
        {
            control.Arrange(GetCell(index));
        }

        return finalSize;
    }

    private Rect GetCell(int index)
    {
        var line = index / lineCapacity;
        var slot = index % lineCapacity;
        return new Rect(
            (WrapsHorizontally ? slot : line) * cell.Width,
            (WrapsHorizontally ? line : slot) * cell.Height,
            cell.Width, cell.Height);
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count || !IsEffectivelyVisible || !this.IsAttachedToVisualTree())
        {
            return null;
        }

        bringingIntoView = index;
        try
        {
            UpdateLayout();
            var container = Realize(index);
            container.Measure(cell);
            container.Arrange(GetCell(index));
            container.BringIntoView();
            InvalidateMeasure();
            return container;
        }
        finally
        {
            bringingIntoView = -1;
        }
    }

    protected override Control? ContainerFromIndex(int index) => realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var pair in realized)
        {
            if (pair.Value == container)
            {
                return pair.Key;
            }
        }

        return -1;
    }

    protected override IEnumerable<Control> GetRealizedContainers() => realized.Values;

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var index = from is Control control ? IndexFromContainer(control) : -1;
        var target = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => Items.Count - 1,
            NavigationDirection.Next => index + 1,
            NavigationDirection.Previous => index - 1,
            NavigationDirection.Down => index + (WrapsHorizontally ? lineCapacity : 1),
            NavigationDirection.Up => index - (WrapsHorizontally ? lineCapacity : 1),
            NavigationDirection.Right => index + (WrapsHorizontally ? 1 : lineCapacity),
            NavigationDirection.Left => index - (WrapsHorizontally ? 1 : lineCapacity),
            _ => index
        };

        if (wrap && Items.Count > 0)
        {
            target = (target % Items.Count + Items.Count) % Items.Count;
        }

        return target == index ? null : ScrollIntoView(target);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        ClearRealized();
        InvalidateMeasure();
    }

    protected override void OnItemsControlChanged(ItemsControl? oldValue)
    {
        // The presenter detaches all visual children after changing the owner.
        realized.Clear();
        viewport = default;
        InvalidateMeasure();
    }

    private void ClearRealized()
    {
        foreach (var index in realized.Keys.ToArray())
        {
            Unrealize(index);
        }
    }

    private Control Realize(int index)
    {
        if (realized.TryGetValue(index, out var existing))
        {
            return existing;
        }

        var item = Items[index];
        var generator = ItemContainerGenerator!;
        var container = generator.NeedsContainer(item, index, out var key)
            ? generator.CreateContainer(item, index, key)
            : (Control)item!;
        generator.PrepareItemContainer(container, item, index);
        var position = realized.Keys.TakeWhile(key => key < index).Count();
        realized.Add(index, container);
        InsertInternalChild(position, container);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private void Unrealize(int index)
    {
        var container = realized[index];
        realized.Remove(index);
        ItemContainerGenerator?.ClearItemContainer(container);
        RemoveInternalChild(container);
    }
}

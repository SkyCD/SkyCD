using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace SkyCD.UI.Controls.Toolbars;

public sealed class ToolbarDockPanel : Panel
{
    internal IReadOnlyList<(ClassicToolbar Toolbar, Rect Slot)> Slots { get; private set; } = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        var slots = Layout(Toolbars(), availableSize.Width);
        return new Size(slots.Select(item => item.Slot.Right).DefaultIfEmpty().Max(), HeightOf(slots));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Slots = Layout(Toolbars(), finalSize.Width);
        foreach (var (toolbar, slot) in Slots)
        {
            toolbar.Arrange(slot);
        }

        return finalSize;
    }

    internal (Rect Slot, double Height) Preview(ClassicToolbar toolbar, int index, int row, double offset)
    {
        var items = Toolbars().Where(item => item.Toolbar != toolbar).ToList();
        items.Insert(index, (toolbar, row, offset));
        var slots = Layout(items, Bounds.Width);
        return (slots.Single(item => item.Toolbar == toolbar).Slot, HeightOf(slots));
    }

    private IEnumerable<(ClassicToolbar Toolbar, int Row, double Offset)> Toolbars() =>
        Children.OfType<ClassicToolbar>().Select(toolbar => (toolbar, toolbar.DockRow, toolbar.DockOffset));

    private static double HeightOf(IReadOnlyList<(ClassicToolbar Toolbar, Rect Slot)> slots) =>
        slots.Count == 0 ? 0 : slots[^1].Slot.Bottom;

    private static List<(ClassicToolbar Toolbar, Rect Slot)> Layout(
        IEnumerable<(ClassicToolbar Toolbar, int Row, double Offset)> items, double width)
    {
        var slots = new List<(ClassicToolbar Toolbar, Rect Slot)>();
        var y = 0d;
        foreach (var group in items.OrderBy(item => item.Row).GroupBy(item => item.Row))
        {
            var row = group.ToArray();
            for (var start = 0; start < row.Length;)
            {
                var end = start + 1;
                var used = Math.Min(width, row[start].Toolbar.DesiredSize.Width);
                var height = row[start].Toolbar.DesiredSize.Height;
                while (end < row.Length && used + row[end].Toolbar.DesiredSize.Width <= width)
                {
                    var size = row[end++].Toolbar.DesiredSize;
                    used += size.Width;
                    height = Math.Max(height, size.Height);
                }

                var x = 0d;
                for (var i = start; i < end; i++)
                {
                    var (toolbar, _, offset) = row[i];
                    var toolbarWidth = Math.Min(width, toolbar.DesiredSize.Width);
                    // Leave room for every toolbar in this row before honoring the preferred offset.
                    x = Math.Clamp(offset, x, Math.Max(x, width - used));
                    slots.Add((toolbar, new Rect(x, y, toolbarWidth, height)));
                    x += toolbarWidth;
                    used -= toolbarWidth;
                }

                y += height;
                start = end;
            }
        }

        return slots;
    }
}

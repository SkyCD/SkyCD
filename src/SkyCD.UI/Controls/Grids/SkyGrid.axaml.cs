using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace SkyCD.UI.Controls.Grids;

/// <summary>A compact, selectable table with a fixed header and virtualized rows.</summary>
public partial class SkyGrid : ListBox
{
    public static readonly StyledProperty<Control?> HeaderProperty =
        AvaloniaProperty.Register<SkyGrid, Control?>(nameof(Header));

    public SkyGrid()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(GotFocusEvent, SelectFocusedRow, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override Type StyleKeyOverride => typeof(ListBox);

    public Control? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    private void SelectFocusedRow(object? sender, FocusChangedEventArgs args)
    {
        if (args.NewFocusedElement is not Visual source ||
            source.FindAncestorOfType<ListBoxItem>() is not { } row)
        {
            return;
        }

        // Focus may move directly into a cell editor that handles its own click.
        var index = IndexFromContainer(row);
        if (index >= 0)
        {
            SetCurrentValue(SelectedIndexProperty, index);
        }
    }
}

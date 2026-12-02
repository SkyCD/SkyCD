using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public sealed class CatalogTreeItem : ListBoxItem
{
    public static readonly StyledProperty<Thickness> IndentProperty =
        AvaloniaProperty.Register<CatalogTreeItem, Thickness>(nameof(Indent));

    private static readonly StyledProperty<bool> CanExpandProperty =
        AvaloniaProperty.Register<CatalogTreeItem, bool>("CanExpand");

    private static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<CatalogTreeItem, bool>("IsExpanded");

    protected override Type StyleKeyOverride => typeof(ListBoxItem);

    public CatalogTreeItem()
    {
        Classes.Add("catalog-tree-row");
        DoubleTapped += OnRowDoubleTapped;
        Bind(CanExpandProperty, new Binding(nameof(BrowserTreeNode.CanExpand)));
        Bind(IsExpandedProperty, new Binding(nameof(BrowserTreeNode.IsExpanded)));
    }

    public Thickness Indent
    {
        get => GetValue(IndentProperty);
        set => SetValue(IndentProperty, value);
    }

    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not BrowserTreeNode { CanExpand: true } node || e.Source is not Visual source)
        {
            return;
        }

        // The chevron and rename editor own their own pointer gestures.
        for (var current = source; current is not null && current != this; current = current.GetVisualParent())
        {
            if (current is Button or TextBox)
            {
                return;
            }
        }

        node.IsExpanded = !node.IsExpanded;
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CatalogTreeItemAutomationPeer(this);

    private sealed class CatalogTreeItemAutomationPeer : ListItemAutomationPeer, IExpandCollapseProvider
    {
        private readonly CatalogTreeItem owner;
        private ExpandCollapseState lastState;

        public CatalogTreeItemAutomationPeer(CatalogTreeItem owner) : base(owner)
        {
            this.owner = owner;
            lastState = ExpandCollapseState;
            owner.PropertyChanged += OnOwnerPropertyChanged;
        }

        public ExpandCollapseState ExpandCollapseState => !owner.GetValue(CanExpandProperty)
            ? ExpandCollapseState.LeafNode
            : owner.GetValue(IsExpandedProperty) ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public bool ShowsMenu => false;

        public void Collapse() => SetExpanded(false);

        public void Expand() => SetExpanded(true);

        private void SetExpanded(bool expanded)
        {
            EnsureEnabled();
            if (owner.DataContext is BrowserTreeNode { CanExpand: true } node)
            {
                node.IsExpanded = expanded;
            }
        }

        private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != CanExpandProperty && e.Property != IsExpandedProperty)
            {
                return;
            }

            var state = ExpandCollapseState;
            if (state != lastState)
            {
                var oldState = lastState;
                lastState = state;
                RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, oldState, state);
            }
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TreeItem;
    }
}

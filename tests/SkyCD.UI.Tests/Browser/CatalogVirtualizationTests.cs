using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Controls.Tree;
using Xunit;

namespace SkyCD.UI.Tests;

public class CatalogVirtualizationTests
{
    [AvaloniaTheory]
    [InlineData(BrowserViewMode.List, "ListModeListBox", true)]
    [InlineData(BrowserViewMode.SmallIcons, "IconGridListBox", false)]
    [InlineData(BrowserViewMode.LargeIcons, "IconGridListBox", false)]
    [InlineData(BrowserViewMode.Tiles, "IconGridListBox", false)]
    [InlineData(BrowserViewMode.Details, "DetailsGrid", false)]
    public void BrowserRealizesOnlyNearbyItemsAndPreservesSelectionOnScroll(
        BrowserViewMode mode, string listName, bool scrollHorizontally)
    {
        var items = Enumerable.Range(0, 10_000)
            .Select(i => new BrowserViewModesTests.TestBrowserItem { Id = $"item-{i}", Name = $"File {i}.txt", DisplayName = $"File {i}.txt" })
            .ToArray();
        var view = new BrowserItemsView
        {
            ViewMode = mode,
            ItemsSource = items,
            DetailsColumns = [new BrowserDetailsColumn { Header = "Name", ValuePath = "Name" }]
        };
        var window = new Window { Width = 720, Height = 420, Content = view };
        window.Show();
        try
        {
            Layout(window);
            var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == listName);
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>()
                .FirstOrDefault(viewer => viewer.Name == "PART_ScrollViewer")
                ?? list.GetVisualDescendants().OfType<ScrollViewer>().First();
            var first = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var second = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
            if (scrollHorizontally)
            {
                Assert.True(second.Bounds.Y > first.Bounds.Y);
            }
            else if (mode != BrowserViewMode.Details)
            {
                Assert.True(second.Bounds.X > first.Bounds.X);
            }

            Assert.Null(list.ContainerFromIndex(5000));
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 150);

            list.SelectedItem = items[0];
            Layout(window);
            list.ScrollIntoView(8500);
            Layout(window);

            Assert.True((scrollHorizontally ? scroll.Offset.X : scroll.Offset.Y) > 500);
            Assert.Contains(items[0], list.SelectedItems!.Cast<object>());
            Assert.Equal(items[8500], list.ContainerFromIndex(8500)?.DataContext);
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 150);

            var middle = scrollHorizontally
                ? new Vector((scroll.Extent.Width - scroll.Viewport.Width) / 2, 0)
                : new Vector(0, (scroll.Extent.Height - scroll.Viewport.Height) / 2);
            scroll.Offset = middle;
            Layout(window);
            Assert.Null(list.ContainerFromIndex(8500));
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 150);

            list.ScrollIntoView(0);
            Layout(window);
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Assert.True(row.IsSelected);
            Assert.Equal(items[0].Name, ControlAutomationPeer.CreatePeerForElement(row).GetName());

            row.Focus();
            var direction = scrollHorizontally ? Key.Down : Key.Right;
            if (mode == BrowserViewMode.Details)
            {
                direction = Key.Down;
            }

            row.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = direction });
            Layout(window);
            Assert.Same(items[1], list.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsRowsStartBelowHeaderAfterSwitchingFolders()
    {
        var largeFolder = Enumerable.Range(0, 1000)
            .Select(i => new BrowserViewModesTests.TestBrowserItem { Id = $"file-{i}", Name = $"File {i}" })
            .ToArray();
        var library = new[] { "Movies", "Music", "Projects" }
            .Select(name => new BrowserViewModesTests.TestBrowserItem { Id = name, Name = name })
            .ToArray();
        var view = new BrowserItemsView
        {
            ViewMode = BrowserViewMode.Details,
            ItemsSource = library,
            DetailsColumns = [new BrowserDetailsColumn { Header = "Name", ValuePath = "Name" }]
        };
        var window = new Window { Width = 720, Height = 420, Content = view };
        window.Show();
        try
        {
            Layout(window);
            var list = Assert.IsType<SkyGrid>(window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == "DetailsGrid"));
            var header = list.Header!;
            var initialGap = GetFirstRowGap();
            Assert.InRange(initialGap, 0, 4);

            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(viewer => viewer.Name == "PART_ScrollViewer");
            foreach (var offset in new[] { 24, 48, 72, 96, 150, 300, 600, 12000 })
            {
                view.ItemsSource = largeFolder;
                Layout(window);
                scroll.Offset = new Vector(0, offset);
                Layout(window);

                view.ItemsSource = library;
                view.SelectedItem = library[0];
                Layout(window);

                Assert.True(scroll.Offset.Y == 0, $"Previous offset: {offset}, current offset: {scroll.Offset.Y}");
                Assert.Equal(initialGap, GetFirstRowGap());
                Assert.Same(library[0], list.ContainerFromIndex(0)?.DataContext);
            }

            double GetFirstRowGap()
            {
                var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
                var rowTop = row.TranslatePoint(default, view)!.Value.Y;
                var headerBottom = header.TranslatePoint(new Point(0, header.Bounds.Height), view)!.Value.Y;
                return rowTop - headerBottom;
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExpandedTreeVirtualizesRowsAndSupportsKeyboardAndAutomationExpansion()
    {
        var leaves = Enumerable.Range(0, 10_000)
            .Select(i => new BrowserTreeNode($"leaf-{i}", $"Folder {i}", "folder"))
            .ToArray();
        var branch = new BrowserTreeNode("branch", "Branch", "folder", leaves, isExpanded: true);
        var root = new BrowserTreeNode("root", "Root", "folder", [branch], isExpanded: true);
        var tree = new VirtualizingTreeView { Roots = [root], IndentStep = 12 };
        var window = new Window { Width = 300, Height = 420, Content = tree };
        window.Show();
        try
        {
            Layout(window);
            Assert.Equal(10_002, tree.ItemCount);
            Assert.InRange(tree.GetRealizedContainers().Count(), 1, 40);
            Assert.Null(tree.ContainerFromIndex(8000));
            var scroll = tree.GetVisualDescendants().OfType<ScrollViewer>().First();

            tree.SelectedItem = leaves[8000];
            tree.FocusNode(leaves[8000]);
            Layout(window);

            Assert.True(scroll.Offset.Y > 500);
            Assert.Null(tree.ContainerFromIndex(0));
            Assert.Equal(leaves[8000], Assert.IsType<VirtualizingTreeItem>(window.FocusManager?.GetFocusedElement()).DataContext);
            Assert.InRange(tree.GetRealizedContainers().Count(), 1, 40);

            var focused = Assert.IsType<VirtualizingTreeItem>(tree.ContainerFromIndex(8002));
            focused.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left });
            Layout(window);
            Assert.Same(branch, tree.SelectedItem);
            var branchRow = Assert.IsType<VirtualizingTreeItem>(tree.ContainerFromIndex(1));
            Assert.Equal(12, branchRow.Indent.Left);
            Assert.Equal(1, AutomationProperties.GetPositionInSet(branchRow));
            Assert.Equal(1, AutomationProperties.GetSizeOfSet(branchRow));
            var peer = ControlAutomationPeer.CreatePeerForElement(branchRow);
            Assert.Equal(AutomationControlType.TreeItem, peer.GetAutomationControlType());
            var expansion = Assert.IsAssignableFrom<IExpandCollapseProvider>(peer);
            Assert.Equal(ExpandCollapseState.Expanded, expansion.ExpandCollapseState);
            expansion.Collapse();
            Layout(window);
            Assert.Equal(2, tree.ItemCount);
            Assert.Equal(ExpandCollapseState.Collapsed, expansion.ExpandCollapseState);

            branchRow.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            Layout(window);
            Assert.Equal(10_002, tree.ItemCount);
            Assert.InRange(tree.GetRealizedContainers().Count(), 1, 40);

            branchRow.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            Layout(window);
            Assert.Same(leaves[0], tree.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}

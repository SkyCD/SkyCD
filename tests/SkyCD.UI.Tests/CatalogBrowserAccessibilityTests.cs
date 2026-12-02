using System.Linq;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Lists;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CatalogBrowserAccessibilityTests
{
    [AvaloniaFact]
    public void DetailsRowsExposeDistinctCatalogNamesOnSelectablePeers()
    {
        var arrival = new CatalogDocument { Name = "Arrival.mkv" };
        var interstellar = new CatalogDocument { Name = "Interstellar.mkv" };
        var details = new DetailsListView { ItemsSource = new[] { arrival, interstellar } };
        var window = new Window { Width = 400, Height = 300, Content = details };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var list = details.FindControl<ListBox>("InnerListBox")!;
            foreach (var item in new[] { arrival, interstellar })
            {
                var row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(item));
                var peer = ControlAutomationPeer.CreatePeerForElement(row);
                Assert.Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
                Assert.Equal(item.Name, peer.GetName());
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CatalogTreePeersExposeNamesAndExpandWithoutASeparateControlElement()
    {
        var arrival = new BrowserTreeNode("arrival", "Arrival.mkv", string.Empty);
        var movies = new BrowserTreeNode("movies", "Movies", string.Empty, [arrival]);
        var tree = new TreeView
        {
            ItemsSource = new[] { movies },
            ItemTemplate = new FuncTreeDataTemplate<BrowserTreeNode>(
                (node, _) => new TextBlock { Text = node.Title }, node => node.Children)
        };
        tree.Classes.Add("catalog-tree");
        var window = new Window { Width = 400, Height = 300, Content = tree };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var folder = Assert.IsType<TreeViewItem>(tree.ContainerFromItem(movies));
            var peer = ControlAutomationPeer.CreatePeerForElement(folder);
            Assert.Equal(AutomationControlType.TreeItem, peer.GetAutomationControlType());
            Assert.Equal("Movies", peer.GetName());

            var expand = peer.GetProvider<IExpandCollapseProvider>();
            Assert.NotNull(expand);
            expand.Expand();
            Dispatcher.UIThread.RunJobs();

            var child = Assert.IsType<TreeViewItem>(folder.ContainerFromItem(arrival));
            Assert.Equal("Arrival.mkv", ControlAutomationPeer.CreatePeerForElement(child).GetName());
            var chevron = folder.GetVisualDescendants().OfType<ToggleButton>()
                .First(button => button.Name == "PART_ExpandCollapseChevron");
            Assert.False(ControlAutomationPeer.CreatePeerForElement(chevron).IsControlElement());
        }
        finally
        {
            window.Close();
        }
    }
}

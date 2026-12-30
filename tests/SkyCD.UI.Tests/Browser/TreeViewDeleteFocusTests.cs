using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Tree;
using Xunit;

namespace SkyCD.UI.Tests;

public class TreeViewDeleteFocusTests
{
    [AvaloniaFact]
    public async Task DeleteTreeNode_KeepsNeighbourContainerAliveSoFocusStaysInTheTree()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(CreateCatalog());

        // The menu bar sits above the tree, matching MainWindow, so focus that escapes the tree
        // lands where the reported bug put it.
        var menuBar = new Menu();
        menuBar.Items.Add(new MenuItem { Header = "File" });

        var treeView = new VirtualizingTreeView
        {
            Roots = viewModel.TreeNodes,
            ItemTemplate = new FuncDataTemplate<BrowserTreeNode>((node, _) => new TextBlock { Text = node?.Title })
        };

        var layout = new DockPanel();
        DockPanel.SetDock(menuBar, Dock.Top);
        layout.Children.Add(menuBar);
        layout.Children.Add(treeView);

        var window = new Window { Width = 400, Height = 400, Content = layout };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var rootNode = viewModel.TreeNodes.Single();
        var moviesNode = rootNode.Children.Single(node => node.Key == "movies");
        var musicNode = rootNode.Children.Single(node => node.Key == "music");
        var moviesContainer = Assert.IsType<VirtualizingTreeItem>(treeView.ContainerFromItem(moviesNode));
        var musicContainerBefore = Assert.IsType<VirtualizingTreeItem>(treeView.ContainerFromItem(musicNode));

        moviesContainer.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(moviesContainer, window.FocusManager?.GetFocusedElement());

        viewModel.SelectedTreeNode = moviesNode;
        // Delete runs off the UI thread, so await the command instead of assuming one dispatcher pass
        // completes it; otherwise the reselection races the delete and the assertion is flaky.
        await viewModel.DeleteItemCommand.ExecuteAsync("tree");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("music", viewModel.SelectedTreeNode?.Key);
        Assert.Null(treeView.ContainerFromItem(moviesNode));
        Assert.False(moviesContainer.IsAttachedToVisualTree());

        // The neighbour keeps the container it already had, which is what gives focus somewhere to land.
        var musicContainerAfter = Assert.IsType<VirtualizingTreeItem>(treeView.ContainerFromItem(musicNode));
        Assert.Same(musicContainerBefore, musicContainerAfter);

        // This is what MainWindow.OnFocusTreeRequested does once the delete completes.
        treeView.FocusNode(viewModel.SelectedTreeNode);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(musicContainerAfter, window.FocusManager?.GetFocusedElement());

        window.Close();
    }

    private static CatalogDocument[] CreateCatalog()
    {
        return
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "movies", Name = "Movies", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "music", Name = "Music", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "projects", Name = "Projects", ParentId = "library", Type = CatalogDocumentType.Folder }
        ];
    }
}

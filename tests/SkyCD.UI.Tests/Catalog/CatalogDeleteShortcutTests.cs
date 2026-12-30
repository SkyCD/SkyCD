using SkyCD.App.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Controls.Tree;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CatalogDeleteShortcutTests
{
    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task DeleteKey_UsesFocusedPane(bool treeFocused, bool rootSelected)
    {
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "folder", Name = "Folder", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "first", Name = "First", ParentId = rootSelected ? "library" : "folder", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "second", Name = "Second", ParentId = rootSelected ? "library" : "folder", Type = CatalogDocumentType.File }
        ]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = vm;
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var root = Assert.Single(vm.TreeNodes);
            var folder = Assert.Single(root.Children);
            root.IsExpanded = true;
            var target = rootSelected ? root : folder;
            vm.SelectedTreeNode = target;
            Dispatcher.UIThread.RunJobs();

            var tree = window.FindControl<VirtualizingTreeView>("MainTreeView")!;
            var browser = window.FindControl<BrowserItemsView>("MainBrowserItemsView")!;
            if (treeFocused)
            {
                var row = Assert.IsType<VirtualizingTreeItem>(tree.ContainerFromItem(target));
                Assert.True(row.Focus());
            }
            else
            {
                browser.FocusActiveControl();
            }

            var selected = vm.BrowserItems.Where(item => item.Type == CatalogDocumentType.File).ToList();
            Assert.Equal(2, selected.Count);
            vm.SelectedBrowserItems = selected;
            Assert.Equal(selected, vm.SelectedBrowserItems.Cast<CatalogDocument>());
            if (!treeFocused)
            {
                Assert.Equal(selected, browser.SelectedItems!.Cast<CatalogDocument>());
            }

            var focused = Assert.IsAssignableFrom<Visual>(window.FocusManager!.GetFocusedElement());
            Control focusedPane = treeFocused ? tree : browser;
            Assert.True(ReferenceEquals(focusedPane, focused) || focusedPane.IsVisualAncestorOf(focused));
            // Deliberately leave stale pane state to exercise the actual key target.
            vm.ActivePane = treeFocused ? ActivePane.Browser : ActivePane.Tree;

            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Dispatcher.UIThread.RunJobs();
            var deletion = Assert.IsAssignableFrom<Task>(vm.DeleteItemCommand.ExecutionTask);
            var popup = Assert.IsType<QuestionDialog>(Assert.Single(window.OwnedWindows));
            // Answer the Yes/No delete confirmation the same way a user would.
            popup.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            await deletion.WaitAsync(TimeSpan.FromSeconds(30));
            Dispatcher.UIThread.RunJobs();

            if (rootSelected)
            {
                Assert.Empty(vm.TreeNodes);
                Assert.Empty(vm.BrowserItems);
            }
            else if (treeFocused)
            {
                Assert.DoesNotContain(root.Children, node => node.Key == folder.Key);
                Assert.Equal("Deleted Folder.", vm.StatusText);
            }
            else
            {
                Assert.Same(folder, vm.SelectedTreeNode);
                Assert.DoesNotContain(vm.BrowserItems, selected.Contains);
            }
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }
}

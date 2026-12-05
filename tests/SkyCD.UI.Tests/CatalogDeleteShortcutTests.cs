using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Dialogs;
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
        using var services = (IContainer)typeof(SkyCD.App.App)
            .GetMethod("CreateAppServiceProvider", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, null)!;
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

            var tree = window.FindControl<CatalogTreeView>("MainTreeView")!;
            var browser = window.FindControl<BrowserItemsView>("MainBrowserItemsView")!;
            if (treeFocused)
            {
                var row = Assert.IsType<CatalogTreeItem>(tree.ContainerFromItem(target));
                Assert.True(row.Focus());
            }
            else
            {
                browser.FocusActiveControl();
            }

            var selected = vm.BrowserItems.Where(item => item.Type == CatalogDocumentType.File).ToList();
            Assert.Equal(2, selected.Count);
            vm.SelectedBrowserItems = selected;
            // Deliberately leave stale pane state to exercise the actual key target.
            vm.ActivePane = treeFocused ? ActivePane.Browser : ActivePane.Tree;

            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Dispatcher.UIThread.RunJobs();
            var popup = window.OwnedWindows.OfType<QuestionDialog>().SingleOrDefault();
            if (popup is not null)
            {
                // Answer the Yes/No delete confirmation the same way a user would.
                popup.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(window.OwnedWindows);
            }

            if (vm.DeleteItemCommand.ExecutionTask is { } deletion)
            {
                await deletion.WaitAsync(TimeSpan.FromSeconds(30));
            }

            if (rootSelected)
            {
                Assert.Null(vm.DeleteItemCommand.ExecutionTask);
                Assert.All(selected, item => Assert.Contains(item, vm.BrowserItems));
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

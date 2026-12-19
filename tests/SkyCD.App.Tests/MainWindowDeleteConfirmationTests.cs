using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MainWindowDeleteConfirmationTests
{
    [Fact]
    public async Task DeleteItemAsksForConfirmationAndDeletesOnYes()
    {
        using var vm = CreateTwoFileCatalog();
        var small = vm.BrowserItems.Single(item => item.Name == "Small.dat");
        vm.SelectedBrowserItems = new List<CatalogDocument> { small };
        var confirmations = new List<(string Title, string Question)>();
        vm.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(true);
        });

        await vm.DeleteItemCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.DeleteItemsTitle), confirmation.Title);
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.DeleteItemConfirm, "Small.dat"),
            confirmation.Question);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == "Small.dat");
        Assert.Contains(vm.BrowserItems, item => item.Name == "Big.dat");
        Assert.Equal("Deleted Small.dat.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteItemKeepsDataWhenConfirmationDeclines()
    {
        using var vm = CreateTwoFileCatalog();
        var small = vm.BrowserItems.Single(item => item.Name == "Small.dat");
        var big = vm.BrowserItems.Single(item => item.Name == "Big.dat");
        vm.SelectedBrowserItems = new List<CatalogDocument> { small, big };
        var statusBefore = vm.StatusText;
        var confirmations = new List<(string Title, string Question)>();
        vm.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(false);
        });

        await vm.DeleteItemCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.DeleteItemsTitle), confirmation.Title);
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.DeleteItemsConfirm, 2, "Small.dat, Big.dat"),
            confirmation.Question);
        Assert.Contains(vm.BrowserItems, item => item.Name == "Small.dat");
        Assert.Contains(vm.BrowserItems, item => item.Name == "Big.dat");
        Assert.Equal(statusBefore, vm.StatusText);
        Assert.False(vm.IsDirtyDocument);
    }

    [Fact]
    public async Task DeleteItemDeletesConfirmedSelectionWhenSelectionChangesWhilePromptIsOpen()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "root", Name = "Root", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "first", Name = "First", ParentId = "root", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "second", Name = "Second", ParentId = "root", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "third", Name = "Third", ParentId = "root", Type = CatalogDocumentType.File }
        ]);
        var first = vm.BrowserItems.Single(item => item.Id == "first");
        var second = vm.BrowserItems.Single(item => item.Id == "second");
        var third = vm.BrowserItems.Single(item => item.Id == "third");
        vm.SelectedBrowserItems = new List<CatalogDocument> { first, second };
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? question = null;
        vm.SetDeleteConfirmation((_, message) =>
        {
            question = message;
            return confirmation.Task;
        });

        var deletion = vm.DeleteItemCommand.ExecuteAsync(ActivePane.Browser);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.DeleteItemsConfirm, 2, "First, Second"), question);
        vm.SelectedBrowserItems = new List<CatalogDocument> { third };
        confirmation.SetResult(true);
        await deletion;

        Assert.Same(third, Assert.Single(vm.BrowserItems));
        Assert.Equal("Deleted First, Second.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteTreeNodeAsksForConfirmationAndDeletesOnYes()
    {
        using var vm = CreateLibraryCatalog();
        var moviesNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;
        vm.ActivePane = ActivePane.Tree;
        var confirmations = new List<(string Title, string Question)>();
        vm.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(true);
        });

        await vm.DeleteItemCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.DeleteItemConfirm, "Movies"),
            confirmation.Question);
        Assert.DoesNotContain(vm.TreeNodes.Single().Children, child => child.Key == "movies");
    }

    [Fact]
    public async Task DeleteTreeNodeKeepsDataWhenConfirmationDeclines()
    {
        using var vm = CreateLibraryCatalog();
        var moviesNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;
        vm.ActivePane = ActivePane.Tree;
        vm.SetDeleteConfirmation((_, _) => Task.FromResult(false));

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Same(moviesNode, vm.SelectedTreeNode);
        Assert.Contains(vm.TreeNodes.Single().Children, child => child.Key == "movies");
        Assert.False(vm.IsDirtyDocument);
    }

    [Fact]
    public async Task DeleteItemProceedsWithoutPromptWhenNoConfirmationIsSet()
    {
        using var vm = CreateTwoFileCatalog();
        var small = vm.BrowserItems.Single(item => item.Name == "Small.dat");
        vm.SelectedBrowserItems = new List<CatalogDocument> { small };

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == "Small.dat");
    }

    private static MainWindowViewModel CreateTwoFileCatalog() =>
        MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument
            {
                Id = "root", Name = "Root", Type = CatalogDocumentType.Folder, ChildrenCount = 2
            },
            new CatalogDocument
            {
                Id = "small", Name = "Small.dat", ParentId = "root", Type = CatalogDocumentType.File, Size = 100
            },
            new CatalogDocument
            {
                Id = "big", Name = "Big.dat", ParentId = "root", Type = CatalogDocumentType.File, Size = 900
            }
        ]);

    private static MainWindowViewModel CreateLibraryCatalog() =>
        MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "movies", Name = "Movies", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "music", Name = "Music", ParentId = "library", Type = CatalogDocumentType.Folder }
        ]);
}

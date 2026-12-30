using SkyCD.Presentation.UserInterfaceCommands.Edit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;

using SkyCD.TestSupport;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.App.Tests;

public sealed class CatalogFindTests
{
    private static readonly CatalogDocument[] Documents =
    [
        new() { Id = "disc-a", Name = "Disc A", Type = CatalogDocumentType.Media },
        new() { Id = "photos-a", ParentId = "disc-a", Name = "Photos", Type = CatalogDocumentType.Folder },
        new() { Id = "nested-a", ParentId = "photos-a", Name = "Trips", Type = CatalogDocumentType.Folder },
        new() { Id = "file-a", ParentId = "nested-a", Name = "Sunset.JPG", Type = CatalogDocumentType.File },
        new() { Id = "disc-b", Name = "Disc B", Type = CatalogDocumentType.Media },
        new() { Id = "photos-b", ParentId = "disc-b", Name = "Photos", Type = CatalogDocumentType.Folder },
        new() { Id = "file-b", ParentId = "photos-b", Name = "sunset.jpg", Type = CatalogDocumentType.File }
    ];

    [Fact]
    public void Search_MatchesMixedCaseAcrossNestedCollapsedEntries()
    {
        var result = CatalogFindService.Search(Documents, "SuNsEt");

        Assert.Equal(2, result.Count);
        Assert.Contains(result, match => match.FullPath == "Disc A / Photos / Trips / Sunset.JPG");
    }

    [Fact]
    public void Search_ParentPathMatchIncludesDescendantsAndSeparateMediaDuplicates()
    {
        var result = CatalogFindService.Search(Documents, "photos");

        Assert.Equal(5, result.Count);
        Assert.Equal(2, result.Count(match => match.Document.Name.Equals("sunset.jpg", System.StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(result, match => match.FullPath.StartsWith("Disc A /", System.StringComparison.Ordinal));
        Assert.Contains(result, match => match.FullPath.StartsWith("Disc B /", System.StringComparison.Ordinal));
    }

    [Fact]
    public void SearchSnapshot_ReusesProjectedPathsAndKeepsMatchingAndOrder()
    {
        var entry = new CatalogDocument { Id = "entry", ParentId = "photos-a", Name = "Photo.jpg" };
        entry.Properties["Note"] = "Restored from a backup";
        CatalogDocument[] snapshot = [.. Documents, entry];

        foreach (var query in new[] { "SUNSET", "Photos / Trips", "Restored from", "missing" })
        {
            Assert.Equal(CatalogFindService.Search(snapshot, query),
                CatalogFindService.SearchSnapshot(snapshot, query, CancellationToken.None));
        }

        var first = CatalogFindService.SearchSnapshot(snapshot, "Trips", CancellationToken.None);
        var next = CatalogFindService.SearchSnapshot(snapshot, "Trips /", CancellationToken.None);
        Assert.Same(first.Single(result => result.Document.Id == "file-a").FullPath, Assert.Single(next).FullPath);

        var updated = snapshot.Where(document => document.Id != "file-a").ToArray();
        Assert.Empty(CatalogFindService.SearchSnapshot(updated, "Trips / Sunset", CancellationToken.None));
    }

    [Fact]
    public void ToolbarFindToggle_OpensAndClosesTheQuickFindBar()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(Documents);

        var toggle = catalog.ToolbarCommands().Single(button => button.Button.CommandId == FindCatalogItemsCommand.Id).Command;
        toggle.Execute(null);
        Assert.True(catalog.IsQuickFilterOpen);

        catalog.QuickFindQuery = "sunset";
        toggle.Execute(null);
        Assert.False(catalog.IsQuickFilterOpen);
        Assert.Equal(string.Empty, catalog.QuickFindQuery);
        Assert.False(catalog.SearchWholeCatalog);
    }

    [Fact]
    public async Task QuickFind_FiltersCurrentChildrenAndRestoresListWhenClearedOrClosed()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(Documents);
        var folder = catalog.TreeNodes.Single(node => node.Key == "disc-a").Children.Single();
        catalog.SelectedTreeNode = folder;
        catalog.FindCatalogCommand.Execute(null);
        Assert.True(catalog.IsQuickFilterOpen);

        catalog.QuickFindQuery = "sunset";
        await WaitForAsync(() => catalog.QuickFindStatus == "No matching catalog entries.");
        Assert.Empty(catalog.VisibleBrowserItems);

        catalog.QuickFindQuery = "tRiP";
        await WaitForAsync(() => catalog.VisibleBrowserItems.Count == 1);
        await WaitForAsync(() => catalog.QuickFindStatus == "1 matching entries.");
        Assert.Equal("nested-a", Assert.Single(catalog.VisibleBrowserItems).Id);

        catalog.QuickFindQuery = string.Empty;
        Assert.Same(catalog.BrowserItems, catalog.VisibleBrowserItems);
        Assert.Equal(string.Empty, catalog.QuickFindStatus);

        catalog.QuickFindQuery = "missing";
        await WaitForAsync(() => catalog.QuickFindStatus == "No matching catalog entries.");
        catalog.CloseQuickFilterCommand.Execute(null);
        Assert.False(catalog.IsQuickFilterOpen);
        Assert.Same(catalog.BrowserItems, catalog.VisibleBrowserItems);
        Assert.Same(folder, catalog.SelectedTreeNode);
        Assert.Equal(string.Empty, catalog.QuickFindStatus);
        Assert.False(catalog.IsDirtyDocument);
    }

    [Fact]
    public async Task QuickFind_CurrentListMatchesBothTheCapturedDisplayNameAndTheFileName()
    {
        const string bookId = "book";
        const string fileName = "scan-001.epub";
        const string title = "Orchard Atlas";
        var book = new CatalogDocument { Id = bookId, Name = fileName, ParentId = "books", Type = CatalogDocumentType.File };
        book.Properties["skycd.preferred_name"] = title;

        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
            [
                new CatalogDocument { Id = "books", Name = "Books", Type = CatalogDocumentType.Media },
                book,
                new CatalogDocument { Id = "notes", Name = "notes.txt", ParentId = "books", Type = CatalogDocumentType.File }
            ]);
        catalog.SelectedTreeNode = catalog.TreeNodes.Single(node => node.Key == "books");
        Assert.Equal(title, catalog.BrowserItems.Single(item => item.Id == bookId).DisplayName);
        catalog.FindCatalogCommand.Execute(null);
        Assert.False(catalog.SearchWholeCatalog);

        foreach (var query in new[] { "  oRcHaRd AtLaS  ", "SCAN-001" })
        {
            catalog.QuickFindQuery = query;
            await WaitForAsync(() => catalog.QuickFindStatus != LocalizationService.Current.Get(TextKeys.FindSearching));

            var match = Assert.Single(catalog.VisibleBrowserItems);
            Assert.Equal(bookId, match.Id);
            Assert.Equal(fileName, match.Name);
            Assert.Equal(title, match.DisplayName);
        }
    }

    [Fact]
    public async Task QuickFind_ShowsTheHostSearchFailureWhenTheCatalogReadFails()
    {
        using var workspace = new TestWorkspace();
        using var database = new CblDatabase("quick-find", new DatabaseConfiguration { Directory = workspace.Root });
        var collection = database.CreateCollection("catalog");
        var repository = new SearchFailureCatalogRepository();
        repository.Initialize(typeof(CatalogDocument), "catalog", collection);
        using var catalog = MainWindowViewModel.CreateForRepository(repository);

        catalog.SearchWholeCatalog = true;
        repository.FailReads = true;
        catalog.QuickFindQuery = "sunset";

        await WaitForAsync(() => catalog.QuickFindStatus != LocalizationService.Current.Get(TextKeys.FindSearching));
        Assert.Equal("Search failed: The catalog could not be read.", catalog.QuickFindStatus);
        Assert.Empty(catalog.QuickFindResults);
    }

    [Fact]
    public async Task QuickFind_UsesLatestQueryAndNavigatesToTheChosenDuplicate()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(Documents);
        catalog.FindCatalogCommand.Execute(null);
        catalog.SearchWholeCatalog = true;
        catalog.QuickFindQuery = "photos";
        catalog.QuickFindQuery = "SUNSET";
        await WaitForAsync(() => catalog.QuickFindResults.Count == 2);
        var selected = Assert.Single(catalog.QuickFindResults, result => result.Document.Id == "file-a");
        Assert.Equal("Disc A / Photos / Trips", selected.Context);

        catalog.SelectedQuickFindResult = selected;
        catalog.OpenQuickFindResultCommand.Execute(null);

        Assert.False(catalog.IsQuickFilterOpen);
        Assert.Equal("nested-a", catalog.SelectedTreeNode?.Key);
        Assert.Equal("file-a", catalog.SelectedBrowserItem?.Id);
        Assert.True(catalog.TreeNodes.Single(node => node.Key == "disc-a").Children.Single().IsExpanded);
        Assert.False(catalog.IsDirtyDocument);
    }

    [Fact]
    public async Task Find_NavigatesFromAnImportedFolderToARepositoryRootFile()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var repositories = container.Resolve<RepositoryManager>();
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        repository.Save("folder", new CatalogDocument
        {
            Id = "folder",
            Name = "Folder",
            Type = CatalogDocumentType.Folder
        });
        repository.Save("nested", new CatalogDocument
        {
            Id = "nested",
            ParentId = "folder",
            Name = "nested.txt",
            Type = CatalogDocumentType.File
        });
        repository.Save("loose", new CatalogDocument
        {
            Id = "loose",
            Name = "root-file.txt",
            Type = CatalogDocumentType.File
        });
        using var catalog = new MainWindowViewModel(repositories);
        var folder = Assert.Single(catalog.TreeNodes);
        Assert.Equal("folder", folder.Key);
        catalog.SelectedTreeNode = folder;
        Assert.Equal("nested", Assert.Single(catalog.BrowserItems).Id);

        using var find = catalog.CreateCatalogFindDialogViewModel();
        find.Query = "root-file.txt";
        await find.SearchCommand.ExecuteAsync(null);
        find.NavigateToResultCommand.Execute(Assert.Single(find.Results));

        Assert.Null(catalog.SelectedTreeNode);
        Assert.Equal("loose", catalog.SelectedBrowserItem?.Id);
        Assert.Contains(catalog.BrowserItems, entry => entry.Id == "folder");
        Assert.Null(repository.Get("loose")!.ParentId);
        Assert.False(catalog.IsDirtyDocument);
    }

    [Fact]
    public async Task QuickFind_NavigatesToAFileInACatalogWithoutFolders()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "first", Name = "a.txt", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "second", Name = "b.txt", Type = CatalogDocumentType.File, ParentId = "" }
        ]);
        catalog.FindCatalogCommand.Execute(null);
        catalog.SearchWholeCatalog = true;
        catalog.QuickFindQuery = "b.txt";
        await WaitForAsync(() => catalog.QuickFindResults.Count == 1);

        catalog.SelectedQuickFindResult = Assert.Single(catalog.QuickFindResults);
        catalog.OpenQuickFindResultCommand.Execute(null);

        Assert.Empty(catalog.TreeNodes);
        Assert.Null(catalog.SelectedTreeNode);
        Assert.Equal("second", catalog.SelectedBrowserItem?.Id);
        Assert.Equal(2, catalog.BrowserItems.Count);
        Assert.False(catalog.IsDirtyDocument);
    }

    [Fact]
    public void ParentNavigation_ShowsRootFilesWithoutAVisibleRootNode()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "folder", Name = "Folder", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "nested", Name = "nested.txt", ParentId = "folder", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "loose", Name = "root.txt", Type = CatalogDocumentType.File }
        ]);

        Assert.Null(catalog.SelectedTreeNode);
        Assert.Equal("folder", Assert.Single(catalog.TreeNodes).Key);
        Assert.Contains(catalog.BrowserItems, entry => entry.Id == "loose");
        catalog.SelectedTreeNode = Assert.Single(catalog.TreeNodes);
        Assert.Equal("nested", Assert.Single(catalog.BrowserItems).Id);
        Assert.True(catalog.NavigateToParentFolderCommand.CanExecute(null));

        catalog.NavigateToParentFolderCommand.Execute(null);

        Assert.Null(catalog.SelectedTreeNode);
        Assert.Contains(catalog.BrowserItems, entry => entry.Id == "loose");
        Assert.False(catalog.NavigateToParentFolderCommand.CanExecute(null));
    }

    private static async Task WaitForAsync(Func<bool> predicate)
    {
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!predicate())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing")]
    public void Search_EmptyOrMissingQueryReturnsNoMatches(string query)
    {
        Assert.Empty(CatalogFindService.Search(Documents, query));
    }

    [Fact]
    public async System.Threading.Tasks.Task NavigateToResult_ExpandsContextSelectsOriginalAndDoesNotDirtyCatalog()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(Documents);
        using var find = catalog.CreateCatalogFindDialogViewModel();
        find.Query = "sunset.jpg";
        await find.SearchCommand.ExecuteAsync(null);

        var result = Assert.Single(find.Results, match => match.Document.Id == "file-a");
        find.NavigateToResultCommand.Execute(result);

        Assert.Equal("nested-a", catalog.SelectedTreeNode?.Key);
        Assert.Equal("file-a", catalog.SelectedBrowserItem?.Id);
        Assert.True(catalog.TreeNodes.Single(node => node.Key == "disc-a").IsExpanded);
        Assert.False(catalog.IsDirtyDocument);
    }

    private sealed class SearchFailureCatalogRepository : CatalogDocumentRepository
    {
        public bool FailReads { get; set; }

        public override IReadOnlyList<CatalogDocument> GetAll() =>
            FailReads ? throw new CatalogReadException() : base.GetAll();
    }

    private sealed class CatalogReadException() : Exception("The catalog could not be read.");
}

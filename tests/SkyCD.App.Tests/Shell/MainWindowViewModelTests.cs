using SkyCD.Presentation.UserInterfaceCommands.File;
using SkyCD.TestSupport;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using DryIoc;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.App.Converters;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Menus;
using SkyCD.UI.Controls.Lists;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.Menus.Context.Browser;
using SkyCD.Presentation.Menus.File;
using SkyCD.Presentation.Menus.View;

namespace SkyCD.App.Tests;

public class MainWindowViewModelTests
{
    private readonly MenuHotKeyConverter gestureConverter = new();

    [Fact]
    public void Constructor_PreservesFoldersWithCaseDistinctIds()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "Folder", Name = "First", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "folder", Name = "Second", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "nested", Name = "second-child.txt", ParentId = "folder", Type = CatalogDocumentType.File }
        ]);

        var children = vm.TreeNodes.Single().Children;
        vm.SelectedTreeNode = children.Single(node => node.Key == "Folder");
        Assert.Empty(vm.BrowserItems);

        vm.SelectedTreeNode = children.Single(node => node.Key == "folder");
        Assert.Equal("nested", Assert.Single(vm.BrowserItems).Id);
    }

    [Fact]
    public void ClearingTreeSelection_ShowsRootsRatherThanRealLibraryChildren()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "other", Name = "Other", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "child", Name = "inside.txt", ParentId = "library", Type = CatalogDocumentType.File },
            new CatalogDocument { Id = "root-file", Name = "top.txt", Type = CatalogDocumentType.File }
        ]);

        vm.SelectedTreeNode = vm.TreeNodes.SelectMany(node => node.Key.Length == 0 ? node.Children : [node])
            .Single(node => node.Key == "library");
        Assert.Equal("child", Assert.Single(vm.BrowserItems).Id);

        vm.SelectedTreeNode = null;

        Assert.Equal(new[] { "library", "other", "root-file" }, vm.BrowserItems.Select(item => item.Id).OrderBy(id => id));
    }

    [Fact]
    public void Constructor_InitializesLegacyShellDefaults()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsStatusBarVisible);
        Assert.Equal("Done.", vm.StatusText);
        Assert.False(vm.IsSaveEnabled);
        Assert.True(vm.IsDeleteEnabled);
        Assert.Equal(BrowserViewMode.Details, vm.CurrentViewMode);
        Assert.Equal("Name", vm.CurrentSortMode);
        Assert.Equal("library", vm.SelectedTreeNode?.Key);
        Assert.NotEmpty(vm.BrowserItems);
        Assert.Equal(vm.BrowserItems[0], vm.SelectedBrowserItem);
    }

    [Fact]
    public void SetViewModeCommand_UpdatesModeAndCheckedState()
    {
        var vm = CreateViewModel();

        vm.SetViewModeCommand.Execute("Tiles");

        Assert.Equal(BrowserViewMode.Tiles, vm.CurrentViewMode);
        Assert.True(vm.IsTilesViewChecked);
        Assert.False(vm.IsDetailsViewChecked);
    }

    [Fact]
    public void ToggleStatusBarCommand_ChangesVisibility()
    {
        var vm = CreateViewModel();

        vm.ToggleStatusBarCommand.Execute(null);

        Assert.False(vm.IsStatusBarVisible);
    }

    [Fact]
    public void BrowserContextMenu_StatusesSubmenu_AssignsAndClearsStatusIconGlyph()
    {
        var vm = CreateViewModel();
        vm.SetStatusVariants(
        [
            new StatusVariantDocument { Name = "Watched", IconGlyph = "check" },
            new StatusVariantDocument { Name = "Favorite", IconGlyph = "star" }
        ]);

        var statusesMenu = vm.BrowserContextMenuItems.Single(item => item.Header == "_Status");
        var watched = statusesMenu.Items.Single(item => item.Header == "Watched");
        var watchedIcon = Assert.IsType<StatusMenuIcon>(watched.Icon);
        Assert.Equal("check", watchedIcon.IconGlyph);
        watched.Command!.Execute(watched.CommandParameter);

        Assert.Equal("Watched", vm.SelectedBrowserItem!.Properties["StatusName"]?.ToString());
        Assert.Equal("check", vm.SelectedBrowserItem.Properties["StatusIconGlyph"]?.ToString());
        Assert.Equal("Watched", vm.SelectedBrowserItem.Status);

        statusesMenu = vm.BrowserContextMenuItems.Single(item => item.Header == "_Status");
        watched = statusesMenu.Items.Single(item => item.Header == "Watched");
        Assert.False(watched.IsEnabled);

        var @default = statusesMenu.Items.Single(item => item.Header == "_Default");
        @default.Command!.Execute(@default.CommandParameter);

        Assert.False(vm.SelectedBrowserItem.Properties.ContainsKey("StatusName"));
        Assert.False(vm.SelectedBrowserItem.Properties.ContainsKey("StatusIconGlyph"));
        Assert.Null(vm.SelectedBrowserItem.Status);
    }

    [Fact]
    public void StatusMenu_MixedSelection_EnablesDefaultAndClearsAssignedStatus()
    {
        var vm = CreateViewModel();
        vm.SetStatusVariants([new StatusVariantDocument { Name = "Watched", IconGlyph = "check" }]);

        var primary = vm.BrowserItems[0];
        var secondary = vm.BrowserItems[1];
        vm.SelectedBrowserItems = new List<CatalogDocument> { secondary };
        vm.ApplyBrowserItemStatusCommand.Execute("Watched");
        Assert.Equal("Watched", secondary.Status);

        vm.SelectedBrowserItems = new List<CatalogDocument> { primary, secondary };
        Assert.Same(primary, vm.SelectedBrowserItem);
        Assert.Null(primary.Status);

        var statusMenu = vm.BrowserContextMenuItems.Single(item => item.Header == "_Status");
        var clearStatus = statusMenu.Items.Single(item => item.Header == "_Default");
        Assert.True(clearStatus.IsEnabled);
        clearStatus.Command!.Execute(clearStatus.CommandParameter);

        Assert.Null(primary.Status);
        Assert.Null(secondary.Status);
        statusMenu = vm.BrowserContextMenuItems.Single(item => item.Header == "_Status");
        Assert.False(statusMenu.Items.Single(item => item.Header == "_Default").IsEnabled);
    }

    [Fact]
    public void StatusMenu_MixedSelection_AppliesOnlyToSupportedItemTypes()
    {
        var vm = CreateViewModel();
        vm.SetStatusVariants(
        [
            new StatusVariantDocument
            {
                Name = "Borrowed",
                IconGlyph = "check",
                ItemTypes = [CatalogDocumentType.Media]
            },
            new StatusVariantDocument
            {
                Name = "Needs inspection",
                IconGlyph = "warning",
                ItemTypes = [CatalogDocumentType.Folder]
            }
        ]);

        var folderItem = vm.BrowserItems.First(item => item.Type == CatalogDocumentType.Folder);
        vm.SelectedTreeNode = vm.TreeNodes
            .SelectMany(root => root.Children)
            .First(node => node.Title == "Movies");
        var mediaItem = vm.BrowserItems.First(item => item.Type == CatalogDocumentType.Media);
        vm.SelectedBrowserItems = new System.Collections.Generic.List<CatalogDocument> { mediaItem, folderItem };

        var statusesMenu = vm.BrowserContextMenuItems.Single(item => item.Header == "_Status");
        Assert.Contains(statusesMenu.Items, item => item.Header == "Borrowed");
        Assert.Contains(statusesMenu.Items, item => item.Header == "Needs inspection");

        var borrowed = statusesMenu.Items.Single(item => item.Header == "Borrowed");
        borrowed.Command!.Execute(borrowed.CommandParameter);

        Assert.Equal("Borrowed", mediaItem.Properties["StatusName"]?.ToString());
        Assert.False(folderItem.Properties.ContainsKey("StatusName"));
    }

    [Fact]
    public void EditMenu_StatusSubmenu_IsDisabledWhenNoItemSelected()
    {
        var vm = CreateViewModel();
        vm.SelectedBrowserItem = null;

        var statusMenu = vm.EditMenuItems.Single(item => item.Key == "edit_status");

        Assert.False(statusMenu.IsEnabled);
        vm.SelectedBrowserItem = vm.BrowserItems.FirstOrDefault();
        Assert.True(statusMenu.IsEnabled);
    }

    [Fact]
    public void EditMenu_FindItemTracksTheQuickFindBarState()
    {
        var vm = CreateViewModel();
        var findItem = Assert.Single(vm.EditMenuItems, item => item.Key == "edit_find");

        Assert.Equal('\u00A0', findItem.Icon);

        vm.FindCatalogCommand.Execute(null);
        Assert.True(vm.IsQuickFilterOpen);
        Assert.Equal('✓', findItem.Icon);

        vm.CloseQuickFilterCommand.Execute(null);
        Assert.Equal('\u00A0', findItem.Icon);
    }

    [Fact]
    public void SetSortModeCommand_AppliesRequestedSortMode()
    {
        var vm = CreateViewModel();

        vm.SetSortModeCommand.Execute("Type");

        Assert.Equal("Type", vm.CurrentSortMode);
        Assert.True(vm.IsSortByTypeChecked);
        Assert.False(vm.IsSortByNameChecked);
        Assert.False(vm.IsSortBySizeChecked);
    }

    [Fact]
    public void SetSortModeCommand_SizeSortMode_UpdatesCheckedState()
    {
        var vm = CreateViewModel();

        vm.SetSortModeCommand.Execute("Size");

        Assert.Equal("Size", vm.CurrentSortMode);
        Assert.True(vm.IsSortBySizeChecked);
        Assert.False(vm.IsSortByNameChecked);
        Assert.False(vm.IsSortByTypeChecked);
    }

    [Fact]
    public void SetSortModeCommand_ChangesCurrentListOrdering()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = musicNode;

        vm.SetSortModeCommand.Execute("Name");
        var firstByName = vm.BrowserItems[0].Name;

        vm.SetSortModeCommand.Execute("Type");
        var firstByType = vm.BrowserItems[0].Name;

        vm.SetSortModeCommand.Execute("Size");
        var firstBySize = vm.BrowserItems[0].Name;

        Assert.Equal("Classical Collection", firstByName);
        Assert.Equal("Classical Collection", firstByType);
        Assert.Equal("Classical Collection", firstBySize);
    }

    [Fact]
    public void SortByColumnCommand_TogglesDirectionForActiveColumnAndStartsAscending()
    {
        var vm = CreateViewModel();

        Assert.Equal("Name", vm.CurrentSortMode);
        Assert.False(vm.IsSortDescending);

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.NameId);
        Assert.Equal("Name", vm.CurrentSortMode);
        Assert.True(vm.IsSortDescending);

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.SizeId);
        Assert.Equal("Size", vm.CurrentSortMode);
        Assert.False(vm.IsSortDescending);
        Assert.True(vm.IsSortBySizeChecked);
        Assert.False(vm.IsSortByNameChecked);
    }

    [Fact]
    public void SortByColumnCommand_MovesArrangeCheckmarkInCachedMenus()
    {
        var vm = CreateViewModel();

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.TypeId);

        Assert.Equal('✓', SingleByKey(vm.ViewMenuItems, "sort_type").Icon);
        Assert.Equal('\u00A0', SingleByKey(vm.ViewMenuItems, "sort_name").Icon);
        Assert.Equal('✓', SingleByKey(vm.BrowserContextMenuItems, "sort_type").Icon);
        Assert.Equal('✓', SingleByKey(vm.TreeContextMenuItems, "sort_type").Icon);
    }

    [Fact]
    public void ArrangeMenus_OfferEverySortableColumn()
    {
        var vm = CreateViewModel();

        var expectedKeys = DetailsColumnsCatalog.All.Select(definition => "sort_" + definition.Id).ToList();
        var actualKeys = FlattenMenuItems(vm.TreeContextMenuItems)
            .Select(item => item.Key)
            .OfType<string>()
            .Where(key => key.StartsWith("sort_", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(expectedKeys, actualKeys);
    }

    [Fact]
    public void SortByColumnCommand_OrdersBySizeInBothDirections()
    {
        var vm = CreateTwoFileCatalog();

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.SizeId);
        Assert.False(vm.IsSortDescending);
        Assert.Equal(new[] { "Small.dat", "Big.dat" }, vm.BrowserItems.Select(item => item.Name));

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.SizeId);
        Assert.True(vm.IsSortDescending);
        Assert.Equal(new[] { "Big.dat", "Small.dat" }, vm.BrowserItems.Select(item => item.Name));
    }

    [Fact]
    public void SortByColumnCommand_PreservesTheSelectedIdWhenNamesDifferOnlyByCase()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "root", Name = "Root", Type = CatalogDocumentType.Folder },
            new CatalogDocument
            {
                Id = "large", Name = "Report.txt", ParentId = "root", Type = CatalogDocumentType.File, Size = 30
            },
            new CatalogDocument
            {
                Id = "small", Name = "report.txt", ParentId = "root", Type = CatalogDocumentType.File, Size = 10
            }
        ]);
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "large");

        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.SizeId);

        Assert.Equal(["small", "large"], vm.BrowserItems.Select(item => item.Id));
        Assert.Same(vm.BrowserItems[1], vm.SelectedBrowserItem);
        Assert.Same(vm.BrowserItems[1], Assert.Single(vm.SelectedBrowserItems.Cast<CatalogDocument>()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SortingPreservesAllSelectedEntries(bool useColumnHeader)
    {
        using var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        var selected = vm.BrowserItems.Reverse().ToList();
        Assert.Equal(2, selected.Count);
        vm.SelectedBrowserItems = selected;
        var command = useColumnHeader ? vm.SortByColumnCommand : vm.SetSortModeCommand;

        command.Execute(DetailsColumnsCatalog.SizeId);

        var restoredSelection = vm.SelectedBrowserItems.Cast<CatalogDocument>().ToArray();
        Assert.Equal(selected.Select(item => item.Id), restoredSelection.Select(item => item.Id));
        Assert.Same(restoredSelection[0], vm.SelectedBrowserItem);
        Assert.All(restoredSelection, item => Assert.Same(vm.BrowserItems.Single(row => row.Id == item.Id), item));
    }

    [Fact]
    public void BrowserItems_UseNaturalNameOrderWithFoldersFirst()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument
            {
                Id = "root", Name = "Root", Type = CatalogDocumentType.Folder, ChildrenCount = 4
            },
            new CatalogDocument
            {
                Id = "zeta-folder", Name = "Zeta", ParentId = "root", Type = CatalogDocumentType.Folder, ChildrenCount = 0
            },
            new CatalogDocument
            {
                Id = "alpha", Name = "Alpha.txt", ParentId = "root", Type = CatalogDocumentType.File, Size = 1
            },
            new CatalogDocument
            {
                Id = "track2", Name = "Track 2.txt", ParentId = "root", Type = CatalogDocumentType.File, Size = 1
            },
            new CatalogDocument
            {
                Id = "track10", Name = "Track 10.txt", ParentId = "root", Type = CatalogDocumentType.File, Size = 1
            }
        ]);

        Assert.Equal(new[] { "Zeta", "Alpha.txt", "Track 2.txt", "Track 10.txt" },
            vm.BrowserItems.Select(item => item.Name));
    }

    [Fact]
    public void SortDirection_SurvivesFolderNavigation()
    {
        var vm = CreateViewModel();
        var moviesNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        var musicNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "music");

        vm.SelectedTreeNode = moviesNode;
        vm.SortByColumnCommand.Execute(DetailsColumnsCatalog.NameId);
        Assert.True(vm.IsSortDescending);
        Assert.Equal("Interstellar.mkv", vm.BrowserItems[0].Name);

        vm.SelectedTreeNode = musicNode;
        vm.SelectedTreeNode = moviesNode;

        Assert.True(vm.IsSortDescending);
        Assert.Equal("Interstellar.mkv", vm.BrowserItems[0].Name);
    }

    [Fact]
    public void ApplySessionState_RestoresSortDirection()
    {
        var vm = CreateTwoFileCatalog();

        vm.ApplySessionState(BrowserViewMode.Details, DetailsColumnsCatalog.SizeId, true, true);

        Assert.Equal("Size", vm.CurrentSortMode);
        Assert.True(vm.IsSortDescending);
        Assert.Equal(new[] { "Big.dat", "Small.dat" }, vm.BrowserItems.Select(item => item.Name));
    }

    private static MainWindowViewModel CreateTwoFileCatalog()
    {
        return MainWindowViewModel.CreateForInMemoryCatalog(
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
    }

    [Fact]
    public void SetViewModeCommand_UpdatesDerivedLayoutFlags()
    {
        var vm = CreateViewModel();

        vm.SetViewModeCommand.Execute("LargeIcons");
        Assert.True(vm.IsIconGridMode);
        Assert.False(vm.IsListLikeMode);
        Assert.False(vm.IsTilesMode);
        Assert.Equal(24, vm.BrowserIconFontSize);

        vm.SetViewModeCommand.Execute("Tiles");
        Assert.True(vm.IsTilesMode);
        Assert.True(vm.IsIconGridMode);
        Assert.False(vm.IsListLikeMode);
        Assert.Equal(300, vm.BrowserGridItemWidth);

        vm.SetViewModeCommand.Execute("Details");
        Assert.True(vm.IsDetailsViewChecked);
        Assert.True(vm.IsListLikeMode);
        Assert.False(vm.IsIconGridMode);
        Assert.True(vm.ShowDetailsColumns);
    }

    [Fact]
    public void SetViewModeCommand_UpdatesPerModeVisibilityProperties()
    {
        var vm = CreateViewModel();

        // Default: Details mode
        Assert.True(vm.IsDetailsMode);
        Assert.False(vm.IsListMode);
        Assert.False(vm.IsSmallIconsMode);
        Assert.False(vm.IsLargeIconsMode);
        Assert.False(vm.IsTilesMode);

        vm.SetViewModeCommand.Execute("List");
        Assert.False(vm.IsDetailsMode);
        Assert.True(vm.IsListMode);
        Assert.False(vm.IsSmallIconsMode);
        Assert.False(vm.IsLargeIconsMode);
        Assert.False(vm.IsTilesMode);

        vm.SetViewModeCommand.Execute("SmallIcons");
        Assert.False(vm.IsDetailsMode);
        Assert.False(vm.IsListMode);
        Assert.True(vm.IsSmallIconsMode);
        Assert.False(vm.IsLargeIconsMode);
        Assert.False(vm.IsTilesMode);

        vm.SetViewModeCommand.Execute("LargeIcons");
        Assert.False(vm.IsDetailsMode);
        Assert.False(vm.IsListMode);
        Assert.False(vm.IsSmallIconsMode);
        Assert.True(vm.IsLargeIconsMode);
        Assert.False(vm.IsTilesMode);

        vm.SetViewModeCommand.Execute("Tiles");
        Assert.False(vm.IsDetailsMode);
        Assert.False(vm.IsListMode);
        Assert.False(vm.IsSmallIconsMode);
        Assert.False(vm.IsLargeIconsMode);
        Assert.True(vm.IsTilesMode);
    }

    [Fact]
    public void SetViewModeCommand_UpdatesBrowserGridItemHeight()
    {
        var vm = CreateViewModel();

        vm.SetViewModeCommand.Execute("LargeIcons");
        Assert.Equal(90, vm.BrowserGridItemHeight);

        vm.SetViewModeCommand.Execute("Tiles");
        Assert.Equal(80, vm.BrowserGridItemHeight);

        vm.SetViewModeCommand.Execute("SmallIcons");
        Assert.Equal(60, vm.BrowserGridItemHeight);
    }

    [Fact]
    public void AllViewModes_HaveExactlyOneCheckedState()
    {
        var vm = CreateViewModel();
        var modes = new[] { "Details", "List", "SmallIcons", "LargeIcons", "Tiles" };

        foreach (var mode in modes)
        {
            vm.SetViewModeCommand.Execute(mode);
            var checkedCount = new[]
                {
                    vm.IsDetailsViewChecked, vm.IsListViewChecked, vm.IsSmallIconsViewChecked,
                    vm.IsLargeIconsViewChecked, vm.IsTilesViewChecked
                }
                .Count(c => c);
            Assert.Equal(1, checkedCount);
        }
    }

    [Fact]
    public void ViewModeSwitching_PreservesSelectedBrowserItemAndMultiSelection()
    {
        var vm = CreateViewModel();
        var moviesItem = vm.BrowserItems.First();
        var musicItem = vm.BrowserItems.Last();

        vm.SelectedBrowserItem = moviesItem;
        vm.SelectedBrowserItems = new List<CatalogDocument> { moviesItem, musicItem };

        var modes = new[] { "List", "SmallIcons", "LargeIcons", "Tiles", "Details" };
        foreach (var mode in modes)
        {
            vm.SetViewModeCommand.Execute(mode);
            Assert.Same(moviesItem, vm.SelectedBrowserItem);
            Assert.Equal(2, vm.SelectedBrowserItems.Count);
            Assert.True(vm.IsDeleteEnabled);
            Assert.True(vm.IsCopyEnabled);
            Assert.True(vm.IsPropertiesEnabled);
        }
    }

    [Fact]
    public async Task BrowserCommands_TargetSelectionConsistentlyAcrossAllViewModes()
    {
        var modes = new[] { "Details", "List", "SmallIcons", "LargeIcons", "Tiles" };
        foreach (var mode in modes)
        {
            var vm = CreateViewModel();
            vm.SetViewModeCommand.Execute(mode);

            var item = vm.BrowserItems.First();
            vm.SelectedBrowserItem = item;

            // Copy command targets selection
            vm.CopyCommand.Execute(ActivePane.Browser);
            Assert.Same(item, vm.ClipboardItem);

            // Delete command targets selection
            await vm.DeleteItemCommand.ExecuteAsync(null);
            Assert.DoesNotContain(vm.BrowserItems, doc => doc.Name == item.Name);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TreeContextMenu_CopyTargetsTheSelectedFolder(bool hasBrowserSelection)
    {
        using var vm = CreateViewModel();
        var movies = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = movies;
        vm.SelectedBrowserItem = hasBrowserSelection ? vm.BrowserItems.First() : null;
        var copy = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.copy");

        Assert.True(copy.Command!.CanExecute(copy.CommandParameter));
        copy.Command.Execute(copy.CommandParameter);

        Assert.Equal(movies.Key, vm.ClipboardItem?.Id);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.Copied, movies.Title), vm.StatusText);
    }

    [Fact]
    public void Cut_UpdatesTheClipboardWithoutChangingTheCatalog()
    {
        using var vm = CreateViewModel();
        var movies = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = movies;
        var source = vm.BrowserItems.Single(item => item.Id == "arrival");
        vm.SelectedBrowserItem = source;

        vm.CutCommand.Execute(null);

        Assert.Same(source, vm.ClipboardItem);
        Assert.Contains(source, vm.BrowserItems);
        Assert.False(vm.IsDirtyDocument);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TreeContextMenu_PasteReportsNoEditAndPreservesDirtyState(bool cut, bool alreadyDirty)
    {
        using var vm = CreateViewModel();
        var movies = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        var music = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = movies;
        var source = vm.BrowserItems.Single(item => item.Id == "arrival");
        vm.SelectedBrowserItem = source;
        if (cut)
            vm.CutCommand.Execute(null);
        else
            vm.CopyCommand.Execute(null);

        vm.IsDirtyDocument = alreadyDirty;
        vm.SelectedTreeNode = music;
        var paste = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.paste");
        Assert.True(paste.Command!.CanExecute(paste.CommandParameter));

        paste.Command.Execute(paste.CommandParameter);

        Assert.Equal(alreadyDirty, vm.IsDirtyDocument);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PasteUnavailable), vm.StatusText);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == source.Name);
        vm.SelectedTreeNode = movies;
        Assert.Contains(vm.BrowserItems, item => item.Id == source.Id);
    }

    [Fact]
    public void ExpandAndCollapseSelectionCommand_UpdatesSelectedTreeNodeExpansion()
    {
        var vm = CreateViewModel();
        var moviesNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;

        vm.ExpandSelectionCommand.Execute("tree");
        Assert.True(moviesNode.IsExpanded);
        Assert.Equal("movies", vm.SelectedTreeNode?.Key);

        vm.CollapseSelectionCommand.Execute("tree");
        Assert.False(moviesNode.IsExpanded);
        Assert.Equal("movies", vm.SelectedTreeNode?.Key);
    }

    [Fact]
    public void ExpansionMenuCommands_OnlyAppearForTreeNodesWithChildren()
    {
        using var vm = CreateViewModel();
        var root = Assert.Single(vm.TreeNodes);
        vm.SelectedTreeNode = root;

        Assert.Contains(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.expand");
        Assert.Contains(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.collapse");
        Assert.DoesNotContain(vm.BrowserContextMenuItems, item =>
            item.BuiltInItem?.CommandId is "skycd.expand" or "skycd.collapse");

        root.Children.Clear();

        Assert.DoesNotContain(vm.TreeContextMenuItems, item =>
            item.BuiltInItem?.CommandId is "skycd.expand" or "skycd.collapse");
    }

    [Fact]
    public void ExpandSelectionCommand_FromListContext_TargetsMatchingFolderNode()
    {
        var vm = CreateViewModel();
        var moviesFolder = vm.BrowserItems.Single(item => item.Name == "Movies");

        vm.SelectedBrowserItem = moviesFolder;
        vm.ExpandSelectionCommand.Execute("list");

        Assert.Equal("movies", vm.SelectedTreeNode?.Key);
        Assert.True(vm.SelectedTreeNode?.IsExpanded);
    }

    [Fact]
    public void NavigateToFolderCommand_WithFolderSelection_SelectsMatchingTreeNode()
    {
        var vm = CreateViewModel();
        var moviesFolder = vm.BrowserItems.Single(item => item.Name == "Movies");

        vm.SelectedBrowserItem = moviesFolder;
        vm.NavigateToFolderCommand.Execute(null);

        Assert.Equal("movies", vm.SelectedTreeNode?.Key);
        Assert.Equal("Navigated to Movies.", vm.StatusText);
    }

    [Fact]
    public void NavigateToFolderCommand_WithMediaSelection_SelectsMatchingTreeNode()
    {
        var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        var mediaItem = vm.BrowserItems.Single(item => item.Name == "Interstellar.mkv");

        vm.SelectedBrowserItem = mediaItem;
        vm.NavigateToFolderCommand.Execute(null);

        Assert.Equal("interstellar", vm.SelectedTreeNode?.Key);
        Assert.Equal("Navigated to Interstellar.mkv.", vm.StatusText);
    }

    [Fact]
    public void OpenCatalogCommand_DoesNotMarkDocumentDirty()
    {
        var vm = CreateViewModel();

        vm.OpenCatalogCommand.Execute(null);

        Assert.False(vm.IsSaveEnabled);
        Assert.False(vm.SaveCatalogCommand.CanExecute(null));
        Assert.Equal("Done.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteThenSave_UpdatesSaveCommandState()
    {
        var vm = CreateViewModel();

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaveEnabled);
        Assert.True(vm.SaveCatalogCommand.CanExecute(null));

        vm.CurrentCatalogPath = @"C:\tmp\catalog.scd";
        vm.SaveCatalogCommand.Execute(null);
        Assert.False(vm.IsSaveEnabled);
        Assert.False(vm.SaveCatalogCommand.CanExecute(null));
        Assert.Equal("Saved catalog to catalog.scd.", vm.StatusText);
    }

    [Fact]
    public void SaveCatalogCommand_WithSubscriber_OnlyRaisesRequest()
    {
        var vm = CreateViewModel();
        vm.IsDirtyDocument = true;
        var raised = false;
        vm.SaveCatalogRequested += (_, _) => raised = true;

        vm.SaveCatalogCommand.Execute(null);

        Assert.True(raised);
        Assert.True(vm.IsDirtyDocument);
    }

    [Fact]
    public void CompleteSaveCatalog_UsesFileNameForUnixStylePath()
    {
        var vm = CreateViewModel();

        vm.CompleteSaveCatalog("/tmp/catalog.scd");

        Assert.Equal("Saved catalog to catalog.scd.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteCommand_EnabledOnlyWhenItemIsSelected()
    {
        var vm = CreateViewModel();
        vm.SelectedBrowserItem = null;

        Assert.False(vm.DeleteItemCommand.CanExecute(null));

        vm.SelectedBrowserItem = vm.BrowserItems[0];

        Assert.True(vm.IsDeleteEnabled);
        Assert.True(vm.DeleteItemCommand.CanExecute(null));

        var deletedName = vm.BrowserItems[0].Name;
        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal($"Deleted {deletedName}.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteCommand_RemovesItemFromVisibleList()
    {
        var vm = CreateViewModel();
        var originalCount = vm.BrowserItems.Count;
        var deletedName = vm.SelectedBrowserItem?.Name;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal(originalCount - 1, vm.BrowserItems.Count);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == deletedName);
    }

    [Fact]
    public async Task DeleteCommand_MultiSelection_RemovesAllSelectedItemsAndFormatsStatus()
    {
        var vm = CreateViewModel();
        var item1 = vm.BrowserItems[0];
        var item2 = vm.BrowserItems[1];
        vm.SelectedBrowserItems = new List<CatalogDocument> { item1, item2 };
        vm.ActivePane = ActivePane.Browser;

        var originalCount = vm.BrowserItems.Count;
        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal(originalCount - 2, vm.BrowserItems.Count);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == item1.Name);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == item2.Name);
        Assert.Equal($"Deleted {item1.Name}, {item2.Name}.", vm.StatusText);
        Assert.True(vm.IsDirtyDocument);
    }

    [Fact]
    public async Task DeleteCommand_TreeSelection_RemovesTreeNodeAndSelectsNextSibling()
    {
        var vm = CreateViewModel();
        var libraryNode = vm.TreeNodes.Single();
        var moviesNode = libraryNode.Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;
        vm.ActivePane = ActivePane.Tree;

        Assert.True(vm.DeleteItemCommand.CanExecute(null));
        Assert.True(vm.IsDeleteEnabled);

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("Deleted Movies.", vm.StatusText);
        Assert.Equal("music", vm.SelectedTreeNode?.Key);
        Assert.DoesNotContain(vm.TreeNodes.Single().Children, child => child.Key == "movies");
        Assert.DoesNotContain(vm.BrowserItems, item => item.Id == "movies");
        Assert.True(vm.IsDirtyDocument);
    }

    [Fact]
    public async Task DeleteCommand_TreeSelection_LastSibling_SelectsPreviousSibling()
    {
        var vm = CreateViewModel();
        var projectsNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "projects");
        vm.SelectedTreeNode = projectsNode;
        vm.ActivePane = ActivePane.Tree;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("music", vm.SelectedTreeNode?.Key);
        Assert.DoesNotContain(vm.TreeNodes.Single().Children, child => child.Key == "projects");
    }

    [Fact]
    public async Task DeleteCommand_TreeSelection_OnlyChild_SelectsParentNode()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "documents", Name = "Documents", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "reports", Name = "Reports", ParentId = "documents", Type = CatalogDocumentType.Folder }
        ]);

        var reportsNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "documents")
            .Children.Single(node => node.Key == "reports");
        vm.SelectedTreeNode = reportsNode;
        vm.ActivePane = ActivePane.Tree;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("documents", vm.SelectedTreeNode?.Key);
        Assert.Empty(vm.TreeNodes.Single().Children.Single(node => node.Key == "documents").Children);
    }

    [Fact]
    public async Task DeleteCommand_TreeSelection_NestedNode_RemovesNodeAndItsDescendantsFromTree()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "music");
        var classicalNode = musicNode.Children.Single(node => node.Key == "classical-collection");
        vm.SelectedTreeNode = classicalNode;
        vm.ActivePane = ActivePane.Tree;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        var refreshedMusicNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "music");
        Assert.DoesNotContain(refreshedMusicNode.Children, child => child.Key == "classical-collection");
        Assert.Equal("concert-2025", vm.SelectedTreeNode?.Key);
    }

    [Fact]
    public async Task DeleteCommand_TreeSelection_DetachesNodeInPlaceLeavingSiblingsUntouched()
    {
        var vm = CreateViewModel();
        var libraryNode = vm.TreeNodes.Single();
        var moviesNode = libraryNode.Children.Single(node => node.Key == "movies");
        var musicNode = libraryNode.Children.Single(node => node.Key == "music");
        musicNode.IsExpanded = true;
        vm.SelectedTreeNode = moviesNode;
        vm.ActivePane = ActivePane.Tree;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        // Surviving nodes keep their identity, so their realized TreeViewItems are not torn down
        // along with the deleted subtree and keyboard focus has somewhere to land.
        Assert.Same(libraryNode, vm.TreeNodes.Single());
        Assert.Same(musicNode, libraryNode.Children.Single(node => node.Key == "music"));
        Assert.True(libraryNode.IsExpanded);
        Assert.True(musicNode.IsExpanded);
    }

    [Fact]
    public async Task DeleteCommand_BrowserSelection_KeepsSelectionAtDeletedPosition()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "alpha", Name = "Alpha", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "beta", Name = "Beta", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "gamma", Name = "Gamma", ParentId = "library", Type = CatalogDocumentType.Folder }
        ]);

        vm.ActivePane = ActivePane.Browser;
        var beta = vm.BrowserItems.Single(item => item.Id == "beta");
        vm.SelectedBrowserItems = new List<CatalogDocument> { beta };

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("Gamma", vm.SelectedBrowserItem?.Name);
        Assert.Equal("Gamma", (vm.SelectedBrowserItems.Cast<CatalogDocument>().Single()).Name);
    }

    [Fact]
    public async Task DeleteCommand_BrowserSelection_LastItem_KeepsSelectionAtEndOfList()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "alpha", Name = "Alpha", ParentId = "library", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "beta", Name = "Beta", ParentId = "library", Type = CatalogDocumentType.Folder }
        ]);

        vm.ActivePane = ActivePane.Browser;
        var beta = vm.BrowserItems.Single(item => item.Id == "beta");
        vm.SelectedBrowserItems = new List<CatalogDocument> { beta };

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("Alpha", vm.SelectedBrowserItem?.Name);
    }

    [Fact]
    public void DeleteCommand_RealLibraryRoot_IsEnabled()
    {
        var vm = CreateViewModel();
        var libraryNode = vm.TreeNodes.Single();
        vm.SelectedTreeNode = libraryNode;
        vm.ActivePane = ActivePane.Tree;

        Assert.True(vm.DeleteItemCommand.CanExecute(null));
        Assert.True(vm.IsDeleteEnabled);
    }

    [Fact]
    public async Task DeleteCommand_TreeFocus_IgnoresStaleBrowserSelection()
    {
        var vm = CreateViewModel();
        var libraryNode = vm.TreeNodes.Single();
        var musicNode = libraryNode.Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = musicNode;

        var browserItemBefore = vm.BrowserItems.First();
        vm.SelectedBrowserItem = browserItemBefore;
        vm.ActivePane = ActivePane.Tree;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal("Deleted Music.", vm.StatusText);
        Assert.Equal("projects", vm.SelectedTreeNode?.Key);
        Assert.DoesNotContain(vm.TreeNodes.Single().Children, child => child.Key == "music");
    }

    [Fact]
    public void SelectingDifferentTreeNode_RefreshesListAndSelectsFirstItem()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");

        vm.SelectedTreeNode = musicNode;

        Assert.NotEmpty(vm.BrowserItems);
        Assert.Equal("music", vm.SelectedTreeNode?.Key);
        Assert.Equal(vm.BrowserItems[0], vm.SelectedBrowserItem);
        Assert.Single(vm.SelectedBrowserItems);
        Assert.Equal(vm.BrowserItems[0], vm.SelectedBrowserItems[0]);
    }

    [Fact]
    public async Task DeleteCommand_SingleItemAfterMultiSelection_DeletesOnlyTargetItem()
    {
        var vm = CreateViewModel();
        var item1 = vm.BrowserItems[0];
        var item2 = vm.BrowserItems[1];
        var item3 = vm.BrowserItems[2];

        // First select multiple items
        vm.SelectedBrowserItems = new List<CatalogDocument> { item1, item2 };
        Assert.Equal(2, vm.SelectedBrowserItems.Count);

        // Then select only item1
        vm.SelectedBrowserItems = new List<CatalogDocument> { item1 };
        vm.ActivePane = ActivePane.Browser;

        var originalCount = vm.BrowserItems.Count;
        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.Equal(originalCount - 1, vm.BrowserItems.Count);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == item1.Name);
        Assert.Contains(vm.BrowserItems, item => item.Name == item2.Name);
        Assert.Contains(vm.BrowserItems, item => item.Name == item3.Name);
        Assert.Equal($"Deleted {item1.Name}.", vm.StatusText);
    }

    [Fact]
    public async Task DeleteCommand_StaleSelectionFromOtherFolder_OnlyDeletesItemsInCurrentFolder()
    {
        var vm = CreateViewModel();
        var libraryItem = vm.BrowserItems.First(item => item.Id == "movies");

        // Navigate to music folder
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = musicNode;
        var musicItem = vm.BrowserItems.First();

        // In case SelectedBrowserItems artificially had stale item from previous folder
        vm.SelectedBrowserItems = new List<CatalogDocument> { libraryItem, musicItem };
        vm.ActivePane = ActivePane.Browser;

        var musicCountBefore = vm.BrowserItems.Count;
        await vm.DeleteItemCommand.ExecuteAsync(null);

        // Only musicItem should be deleted because libraryItem is not in current folder
        Assert.Equal(musicCountBefore - 1, vm.BrowserItems.Count);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == musicItem.Name);
        Assert.Equal($"Deleted {musicItem.Name}.", vm.StatusText);

        // Switch back to library to ensure libraryItem was not deleted
        vm.SelectedTreeNode = vm.TreeNodes[0];
        Assert.Contains(vm.BrowserItems, item => item.Id == "movies");
    }

    [Fact]
    public async Task DeleteCommand_InBrowserList_PreservesSelectedTreeNodeAndExpandedState()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        vm.TreeNodes[0].IsExpanded = true;
        musicNode.IsExpanded = true;
        vm.SelectedTreeNode = musicNode;
        vm.ActivePane = ActivePane.Browser;

        var targetItem = vm.BrowserItems.First();
        vm.SelectedBrowserItems = new List<CatalogDocument> { targetItem };

        await vm.DeleteItemCommand.ExecuteAsync(null);

        // SelectedTreeNode must remain music
        Assert.NotNull(vm.SelectedTreeNode);
        Assert.Equal("music", vm.SelectedTreeNode.Key);

        // SelectedTreeNode must be the exact reference inside TreeNodes
        var currentMusicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        Assert.Same(currentMusicNode, vm.SelectedTreeNode);

        // Expanded state should be preserved
        Assert.True(vm.TreeNodes[0].IsExpanded);
        Assert.True(currentMusicNode.IsExpanded);
    }

    [Fact]
    public void TreeAndListItems_ExposeIconGlyphs()
    {
        var vm = CreateViewModel();

        Assert.All(vm.TreeNodes, node => Assert.False(string.IsNullOrWhiteSpace(node.IconGlyph)));
        Assert.All(vm.TreeNodes.SelectMany(node => node.Children),
            node => Assert.False(string.IsNullOrWhiteSpace(node.IconGlyph)));
        Assert.All(vm.BrowserItems, item => Assert.False(string.IsNullOrWhiteSpace(item.IconGlyph)));
    }

    [Fact]
    public void OpenCatalogCommand_TracksLifecycleAndResetsProgressVisuals()
    {
        var vm = CreateViewModel();

        vm.OpenCatalogCommand.Execute(null);

        Assert.False(vm.IsProgressVisible);
        Assert.Equal(0, vm.ProgressValue);
        Assert.Equal("Done.", vm.StatusText);
        Assert.Equal(["Loading catalog...", "Parsing catalog...", "Updating browser...", "Done."],
            vm.StatusTransitions);
        Assert.Equal([0, 35, 80, 100, 0], vm.ProgressTransitions);
    }

    [Fact]
    public void RefreshCommand_TracksUpdatingParsingLifecycle()
    {
        var vm = CreateViewModel();

        vm.RefreshCommand.Execute(null);

        Assert.Equal(["Updating view...", "Parsing catalog...", "Done."], vm.StatusTransitions);
        Assert.Equal([0, 60, 100, 0], vm.ProgressTransitions);
        Assert.False(vm.IsProgressVisible);
    }

    [Fact]
    public async Task AddItemMenuAndShortcutRaiseTheSameWindowRequest()
    {
        using var vm = CreateViewModel();
        var requests = 0;
        EventHandler handleRequest = (sender, _) =>
        {
            Assert.Same(vm, sender);
            requests++;
        };
        vm.AddToListRequested += handleRequest;

        var edit = Assert.Single(vm.EditMenuItems, item => item.BuiltInItem?.CommandId == "skycd.add");
        var browser = Assert.Single(vm.BrowserContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.add");
        Assert.Same(vm.AddItemCommand, edit.Command);
        Assert.Same(vm.AddItemCommand, browser.Command);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(edit.Command).ExecuteAsync(null);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(browser.Command).ExecuteAsync(null);
        await vm.AddItemCommand.ExecuteAsync(null);

        Assert.Equal(3, requests);
        vm.AddToListRequested -= handleRequest;
        vm.AddItemCommand.Execute(null);
        Assert.Equal(3, requests);
    }

    [Fact]
    public void AddImportedItem_AddsVisibleItemAndMarksDocumentDirty()
    {
        var vm = CreateViewModel();
        var originalCount = vm.BrowserItems.Count;

        vm.AddImportedItem("Imported Folder");

        Assert.Equal(originalCount + 1, vm.BrowserItems.Count);
        Assert.Contains(vm.BrowserItems, item => item.Name == "Imported Folder");
        Assert.True(vm.IsDirtyDocument);
        Assert.Equal("Imported Folder", vm.SelectedBrowserItem?.Name);
    }

    [Fact]
    public void AddImportedItem_LeavesNewFolderSizeUnknown()
    {
        var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes.Single();

        vm.AddImportedItem("Imported Folder");

        var imported = Assert.Single(vm.BrowserItems, item => item.Name == "Imported Folder");
        Assert.False(imported.HasKnownSize);
        Assert.Equal(string.Empty, imported.DisplaySize);
    }

    [Fact]
    public async Task DeleteCommand_InMemoryCatalog_RecalculatesAncestorSizes()
    {
        var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "interstellar");

        await vm.DeleteItemCommand.ExecuteAsync(null);

        vm.SelectedTreeNode = vm.TreeNodes.Single();
        var movies = Assert.Single(vm.BrowserItems, item => item.Id == "movies");
        Assert.Equal(SkyCD.Text.Formatting.SizeFormatting.FormatBytes(9400000000L, "0.##"), movies.DisplaySize);
    }

    [Fact]
    public void NewCatalogCommand_WithSubscriber_OnlyRaisesRequest()
    {
        var vm = CreateViewModel();
        var raised = false;
        vm.NewCatalogRequested += (_, _) => raised = true;
        vm.IsDirtyDocument = true;

        vm.NewCatalogCommand.Execute(null);

        Assert.True(raised);
        Assert.True(vm.IsDirtyDocument);
    }

    [Fact]
    public void OpenCatalogCommand_WithSubscriber_OnlyRaisesRequest()
    {
        var vm = CreateViewModel();
        var raised = false;
        vm.OpenCatalogRequested += (_, _) => raised = true;

        vm.OpenCatalogCommand.Execute(null);

        Assert.True(raised);
        Assert.False(vm.IsDirtyDocument);
    }

    [Fact]
    public void OpenAboutCommand_RaisesAboutRequest_WhenSubscriberIsPresent()
    {
        var vm = CreateViewModel();
        var raised = false;
        vm.AboutRequested += (_, _) => raised = true;

        vm.OpenAboutCommand.Execute(null);

        Assert.True(raised);
        Assert.Equal("Done.", vm.StatusText);
    }

    [Fact]
    public void OpenAboutCommand_WithoutSubscriber_UsesFallbackStatus()
    {
        var vm = CreateViewModel();

        vm.OpenAboutCommand.Execute(null);

        Assert.Equal("About dialog is not implemented yet.", vm.StatusText);
    }

    [Fact]
    public void OpenOptionsCommand_RaisesRequest_WhenSubscriberIsPresent()
    {
        var vm = CreateViewModel();
        OptionsDialogRequestedEventArgs? request = null;
        vm.OptionsRequested += (_, args) => request = args;

        vm.OpenOptionsCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal(2, request!.Dialog.Languages.Count);
        Assert.Equal("English", request.Dialog.Languages[0].Name);
        Assert.Equal("Lithuanian", request.Dialog.Languages[1].Name);

        request.Complete(true, @"C:\Plugins", "Lithuanian");
        Assert.Equal("Options saved (Language: Lithuanian).", vm.StatusText);
    }

    [Fact]
    public void OpenOptionsCommand_WithoutSubscriber_UsesFallbackStatus()
    {
        var vm = CreateViewModel();

        vm.OpenOptionsCommand.Execute(null);

        Assert.Equal("Options dialog is not implemented yet.", vm.StatusText);
    }

    [Fact]
    public void SaveCatalogAsCommand_WithSubscriber_OnlyRaisesRequest()
    {
        var vm = CreateViewModel();
        var raised = false;
        vm.SaveCatalogAsRequested += (_, _) => raised = true;

        vm.SaveCatalogAsCommand.Execute(null);

        Assert.True(raised);
        Assert.Null(vm.CurrentCatalogPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("existing.json")]
    public async Task SaveCatalogAsWithoutPickerKeepsTheCurrentPathAndDirtyState(string? existingPath)
    {
        using var vm = CreateViewModel();
        vm.CurrentCatalogPath = existingPath;
        vm.IsDirtyDocument = true;

        var menuItem = FileMenuItem(vm, "skycd.save-catalog-as");
        Assert.Same(vm.SaveCatalogAsCommand, menuItem.Command);
        await vm.SaveCatalogAsCommand.ExecuteAsync(null);

        Assert.Equal(existingPath, vm.CurrentCatalogPath);
        Assert.True(vm.IsDirtyDocument);
    }

    [Fact]
    public void CompleteSaveCatalogAs_SetsCurrentPathAndClearsDirtyFlag()
    {
        var vm = CreateViewModel();
        vm.IsDirtyDocument = true;

        vm.CompleteSaveCatalogAs(@"C:\tmp\catalog.scd");

        Assert.False(vm.IsDirtyDocument);
        Assert.Equal(@"C:\tmp\catalog.scd", vm.CurrentCatalogPath);
        Assert.Equal("Saved catalog as catalog.scd.", vm.StatusText);
    }

    [Fact]
    public void OpenCatalogStatePathFollowsSaveAsAndNewCatalog()
    {
        using var vm = CreateViewModel();
        var state = new OpenCatalogState();
        vm.AttachOpenCatalogState(state);
        vm.CompleteSaveCatalogAs("catalog.scd", "legacy-scd");

        Assert.Equal("catalog.scd", state.Path);
        Assert.Equal("legacy-scd", state.FileFormatId);

        vm.CompleteNewCatalog();

        Assert.Null(state.Path);
        Assert.Null(state.FileFormatId);
    }

    [Fact]
    public void CurrentCatalogFormatIdTracksOpenAndSaveOperations()
    {
        using var vm = CreateViewModel();
        var state = new OpenCatalogState();
        vm.CurrentCatalogPath = "opened.scd";
        vm.AttachOpenCatalogState(state);
        vm.CompleteOpenCatalog("legacy-scd");

        Assert.Equal("legacy-scd", vm.CurrentCatalogFormatId);
        Assert.Equal("legacy-scd", state.FileFormatId);

        vm.CompleteSaveCatalogAs("converted.json", "json");

        Assert.Equal("json", vm.CurrentCatalogFormatId);
        Assert.Equal("json", state.FileFormatId);

        vm.CurrentCatalogPath = "renamed.json";

        Assert.Null(vm.CurrentCatalogFormatId);
        Assert.Null(state.FileFormatId);
    }

    [Fact]
    public void CompleteSaveCatalogAs_UsesFileNameForUnixStylePath()
    {
        var vm = CreateViewModel();

        vm.CompleteSaveCatalogAs("/tmp/catalog.scd");

        Assert.Equal("Saved catalog as catalog.scd.", vm.StatusText);
    }

    [Fact]
    public void OpenPropertiesCommand_RaisesRequestWithSelectedObjectValues()
    {
        var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedBrowserItem =
            vm.BrowserItems.First(item => item.Type != SkyCD.Documents.Enum.CatalogDocumentType.Folder);
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal(vm.SelectedBrowserItem?.Name, request!.Dialog.Name);
        Assert.Equal(vm.SelectedBrowserItem?.IconGlyph, request.Dialog.IconGlyph);
        Assert.Equal(string.Empty, request.Dialog.Comments);
        Assert.NotEmpty(request.Dialog.InfoProperties);
    }

    [Fact]
    public void OpenPropertiesCommand_SizeMatchesBrowserAndRemainsRawAfterAccepting()
    {
        const string rawSize = "503206458";
        var document = new CatalogDocument
        {
            Id = "file",
            Name = "file.bin",
            ParentId = "library",
            Type = CatalogDocumentType.File,
            Size = 503206458,
            Properties = new() { ["Size"] = rawSize, ["Attributes"] = "32" }
        };
        var vm = MainWindowViewModel.CreateForInMemoryCatalog([
            new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            document
        ]);
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "file");
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal($"{document.DisplaySize} ({document.Size.ToString("N0", CultureInfo.CurrentUICulture)} bytes)", request!.Dialog.InfoProperties["Size"]);
        Assert.Equal("Archive", request.Dialog.InfoProperties["Attributes"]);
        Assert.Equal(rawSize, request.Dialog.GetProperties()["Size"]);
        Assert.Equal("32", request.Dialog.GetProperties()["Attributes"]);
        request.Complete(true, request.Dialog.Comments);
        request = null;
        vm.OpenPropertiesCommand.Execute(null);
        Assert.NotNull(request);
        Assert.Equal(rawSize, request!.Dialog.GetProperties()["Size"]);
        Assert.Equal(rawSize, document.Properties["Size"]);
    }

    [Fact]
    public void OpenPropertiesCommand_FolderItem_ShowsSizeWithoutOtherInfoRows()
    {
        var vm = CreateViewModel();
        vm.SelectedTreeNode = vm.TreeNodes[0];
        vm.SelectedBrowserItem =
            vm.BrowserItems.First(item => item.Type == SkyCD.Documents.Enum.CatalogDocumentType.Folder);
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        // A folder carries its accumulated total on the document rather than in stored properties, so the
        // Properties tab is no longer empty: it shows the size row and nothing else.
        Assert.True(request!.Dialog.HasInfoTab);
        var row = Assert.Single(request.Dialog.InfoProperties);
        Assert.Equal("Size", row.Key);
        Assert.Equal("0 b (0 bytes)", row.Value);
    }

    [Fact]
    public void OpenPropertiesCommand_TreeNode_ShowsSizeWithoutOtherInfoRows()
    {
        var vm = CreateViewModel();
        vm.SelectedBrowserItem = null;
        vm.SelectedTreeNode = vm.TreeNodes[0];
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.True(request!.Dialog.HasInfoTab);
        var row = Assert.Single(request.Dialog.InfoProperties);
        Assert.Equal("Size", row.Key);
        Assert.Equal("0 b (0 bytes)", row.Value);
    }

    [Theory]
    [InlineData(CatalogDocumentType.File, false)]
    [InlineData(CatalogDocumentType.Folder, false)]
    [InlineData(CatalogDocumentType.NetworkFolder, false)]
    [InlineData(CatalogDocumentType.Media, false)]
    [InlineData(CatalogDocumentType.Folder, true)]
    public void OpenPropertiesCommand_ShowsGeneralFieldsWithoutDuplicatingInfoRows(CatalogDocumentType type, bool tree)
    {
        var entry = new CatalogDocument
        {
            Id = tree ? "root" : "entry",
            ParentId = tree ? null : "root",
            Name = "Item",
            Type = type,
            Properties = new SkyCD.Documents.Collections.PropertiesCollection
            {
                ["nAmE"] = "Stored name",
                [KnownPropertyKeys.RealDirectoryName] = "Stored directory",
                ["cOmMeNt"] = "Imported comment",
                ["Comments"] = "Other comment",
                [KnownPropertyKeys.FullName] = "/item"
            }
        };
        var root = new CatalogDocument { Id = "root", Name = "Root", Type = CatalogDocumentType.Folder };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(tree ? [entry] : [root, entry]);
        vm.SelectedTreeNode = vm.TreeNodes.Single(node => node.Key == "root");
        vm.ActivePane = tree ? ActivePane.Tree : ActivePane.Browser;
        if (!tree)
        {
            vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "entry");
        }
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal("Item", request.Dialog.Name);
        Assert.Equal("Imported comment", request.Dialog.Comments);
        Assert.Equal(["Comments", "Full name", "Size"], request.Dialog.InfoProperties.Keys);
        Assert.Equal("Stored name", request.Dialog.GetProperties()["Name"]);
        Assert.Equal("Stored directory", request.Dialog.GetProperties()[KnownPropertyKeys.RealDirectoryName]);
        request.Complete(false, "Canceled comment");
        Assert.Equal("Imported comment", entry.Properties["Comment"]);

        request = null;
        vm.OpenPropertiesCommand.Execute(null);
        Assert.NotNull(request);
        Assert.Equal("Imported comment", request.Dialog.Comments);
        request.Complete(true, request.Dialog.Comments);
        Assert.Equal("Stored name", entry.Properties["Name"]);
        Assert.Equal("Stored directory", entry.Properties[KnownPropertyKeys.RealDirectoryName]);
        Assert.Equal("Imported comment", entry.Properties["Comment"]);
        Assert.Equal("Other comment", entry.Properties["Comments"]);
    }

    [Fact]
    public void OpenPropertiesCommand_TreeActive_UsesTreeNodeInsteadOfBrowserItem()
    {
        var vm = CreateViewModel();
        var moviesNode = vm.TreeNodes[0].Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;
        vm.SelectedBrowserItem = vm.BrowserItems.First();
        vm.ActivePane = ActivePane.Tree;

        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal(moviesNode.Title, request!.Dialog.Name);
        Assert.Equal(moviesNode.IconGlyph, request.Dialog.IconGlyph);
        Assert.Equal("tree:movies", request.Dialog.ObjectKey);
    }

    [Fact]
    public void OpenPropertiesCommand_Accepted_PersistsCommentsAndMarksDocumentDirty()
    {
        var vm = CreateViewModel();
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        request!.Dialog.Comments = "Updated comment";
        request.Complete(true, request.Dialog.Comments);

        Assert.True(vm.IsDirtyDocument);
        Assert.Equal("Done.", vm.StatusText);

        vm.IsDirtyDocument = false;
        request = null;
        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        Assert.Equal("Updated comment", request!.Dialog.Comments);
    }

    [Fact]
    public void OpenPropertiesCommand_Accepted_RenamesSelectedBrowserItem()
    {
        var vm = CreateViewModel();
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        var originalName = vm.SelectedBrowserItem!.Name;
        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        request!.Dialog.Name = "Renamed Item";
        request.Complete(true, request.Dialog.Comments);

        Assert.Equal("Renamed Item", vm.SelectedBrowserItem?.Name);
        Assert.DoesNotContain(vm.BrowserItems, item => item.Name == originalName);
    }

    [Fact]
    public void OpenPropertiesCommand_Canceled_DiscardsCommentChanges()
    {
        var vm = CreateViewModel();
        PropertiesDialogRequestedEventArgs? request = null;
        vm.PropertiesRequested += (_, args) => request = args;

        vm.OpenPropertiesCommand.Execute(null);

        Assert.NotNull(request);
        request!.Dialog.Comments = "Draft comment";
        request.Complete(false, request.Dialog.Comments);

        Assert.False(vm.IsDirtyDocument);

        request = null;
        vm.OpenPropertiesCommand.Execute(null);
        Assert.NotNull(request);
        Assert.Equal(string.Empty, request!.Dialog.Comments);
    }

    [Fact]
    public void ApplySessionState_RestoresViewSortAndStatusBarAndRefreshesOrdering()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = musicNode;

        vm.ApplySessionState(BrowserViewMode.LargeIcons, "Type", false);

        Assert.Equal(BrowserViewMode.LargeIcons, vm.CurrentViewMode);
        Assert.Equal("Type", vm.CurrentSortMode);
        Assert.False(vm.IsStatusBarVisible);
        Assert.Equal("Classical Collection", vm.BrowserItems[0].Name);
    }

    [Fact]
    public void AllSortModes_HaveExactlyOneCheckedState()
    {
        var vm = CreateViewModel();

        foreach (var mode in new[] { "Name", "Type", "Size" })
        {
            vm.SetSortModeCommand.Execute(mode);

            var checkedCount = new[] { vm.IsSortByNameChecked, vm.IsSortByTypeChecked, vm.IsSortBySizeChecked }
                .Count(c => c);
            Assert.Equal(1, checkedCount);
            Assert.Equal(mode, vm.CurrentSortMode);
        }
    }

    [Fact]
    public void Constructor_UsesInjectedDataStoreForTreeAndList()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument
            {
                Id = "root",
                Name = "Root",
                ParentId = null,
                Type = SkyCD.Documents.Enum.CatalogDocumentType.Folder,
                Size = 0,
                ChildrenCount = 1
            },
            new CatalogDocument
            {
                Id = "sample",
                Name = "Sample.txt",
                ParentId = "root",
                Type = SkyCD.Documents.Enum.CatalogDocumentType.File,
                Size = 12288,
                ChildrenCount = 0
            }
        ]);

        Assert.Equal("root", vm.SelectedTreeNode?.Key);
        Assert.Single(vm.BrowserItems);
        Assert.Equal("Sample.txt", vm.BrowserItems[0].Name);
    }

    [Fact]
    public void NavigateToParentFolderCommand_NavigatesToParentAndUpdatesStatus()
    {
        var vm = CreateViewModel();
        var musicNode = vm.TreeNodes[0].Children.Single(node => node.Key == "music");
        var classicalNode = musicNode.Children.Single(node => node.Key == "classical-collection");

        vm.SelectedTreeNode = classicalNode;
        Assert.True(vm.NavigateToParentFolderCommand.CanExecute(null));

        vm.NavigateToParentFolderCommand.Execute(null);
        Assert.Equal("music", vm.SelectedTreeNode?.Key);
        Assert.Equal("Navigated to Music.", vm.StatusText);

        Assert.True(vm.NavigateToParentFolderCommand.CanExecute(null));
        vm.NavigateToParentFolderCommand.Execute(null);
        Assert.Equal("library", vm.SelectedTreeNode?.Key);
        Assert.Equal("Navigated to Library.", vm.StatusText);

        Assert.False(vm.NavigateToParentFolderCommand.CanExecute(null));
    }

    [Fact]
    public void NavigateToParentFolderCommand_WhenAtRootNode_CannotExecute()
    {
        var vm = CreateViewModel();
        Assert.Equal("library", vm.SelectedTreeNode?.Key);

        Assert.False(vm.NavigateToParentFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task DeleteCommand_BrowserPane_RaisesFocusBrowserRequested()
    {
        var vm = CreateViewModel();
        vm.ActivePane = ActivePane.Browser;
        var focusRaised = false;
        vm.FocusBrowserRequested += (_, _) => focusRaised = true;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.True(focusRaised);
        Assert.Equal(ActivePane.Browser, vm.ActivePane);
    }

    [Fact]
    public async Task DeleteCommand_TreePane_RaisesFocusTreeRequested()
    {
        var vm = CreateViewModel();
        var moviesNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "movies");
        vm.SelectedTreeNode = moviesNode;
        vm.ActivePane = ActivePane.Tree;

        var focusRaised = false;
        vm.FocusTreeRequested += (_, _) => focusRaised = true;

        await vm.DeleteItemCommand.ExecuteAsync(null);

        Assert.True(focusRaised);
        Assert.Equal(ActivePane.Tree, vm.ActivePane);
    }

    [Fact]
    public void ContextMenuItems_KeepIdentityWhenSelectionChanges()
    {
        var vm = CreateViewModel();
        var treeMenu = vm.TreeContextMenuItems;
        var browserMenu = vm.BrowserContextMenuItems;

        vm.SelectedTreeNode = vm.TreeNodes.Single().Children.Single(node => node.Key == "music");
        vm.SelectedBrowserItem = vm.BrowserItems.First();

        // An open ContextMenu binds ItemsSource to these; replacing the list tears its items down
        // while the user is still clicking one.
        Assert.Same(treeMenu, vm.TreeContextMenuItems);
        Assert.Same(browserMenu, vm.BrowserContextMenuItems);
    }

    [Fact]
    public void SetViewModeCommand_MovesCheckmarkInCachedMenus()
    {
        var vm = CreateViewModel();

        vm.SetViewModeCommand.Execute("Tiles");

        Assert.Equal('✓', SingleByKey(vm.TreeContextMenuItems, "view_tiles").Icon);
        Assert.Equal('\u00A0', SingleByKey(vm.TreeContextMenuItems, "view_details").Icon);
        Assert.Equal('✓', SingleByKey(vm.BrowserContextMenuItems, "view_tiles").Icon);
        Assert.Equal('✓', SingleByKey(vm.ViewMenuItems, "view_tiles").Icon);
        Assert.Equal('\u00A0', SingleByKey(vm.ViewMenuItems, "view_details").Icon);
    }

    [Fact]
    public void SetSortModeCommand_MovesCheckmarkInCachedContextMenus()
    {
        var vm = CreateViewModel();

        vm.SetSortModeCommand.Execute("Size");

        Assert.Equal('✓', SingleByKey(vm.TreeContextMenuItems, "sort_size").Icon);
        Assert.Equal('\u00A0', SingleByKey(vm.TreeContextMenuItems, "sort_name").Icon);
    }

    [Fact]
    public void MenuItems_WithShortcut_DisplayGestureAndRegisterItUnlessWindowHandlesIt()
    {
        var vm = CreateViewModel();

        var shortcutItems = AllMenuItems(vm)
            .Where(item => item.HotKey is not null || item.InputGesture is not null)
            .ToList();

        Assert.NotEmpty(shortcutItems);
        var treeCopy = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.copy");
        var treePaste = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.paste");
        Assert.Equal("Ctrl+C", treeCopy.InputGesture);
        Assert.Equal("Ctrl+V", treePaste.InputGesture);
        Assert.Null(treeCopy.HotKey);
        Assert.Null(treePaste.HotKey);

        // The window routes clipboard and catalog Delete shortcuts according to focus.
        Assert.All(shortcutItems, item =>
        {
            if (ReferenceEquals(item, treeCopy) || ReferenceEquals(item, treePaste) ||
                item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true)
            {
                Assert.Null(item.HotKey);
            }
            else
            {
                Assert.Equal(item.InputGesture, item.HotKey);
            }

            Assert.IsType<KeyGesture>(gestureConverter.Convert(item.InputGesture, typeof(KeyGesture), null, CultureInfo.InvariantCulture));
        });
    }

    [Fact]
    public void FileMenu_OffersOnlyCatalogFileOperations()
    {
        var vm = CreateViewModel();
        var localization = LocalizationService.Current;

        string[] expectedActions =
        [
            "skycd.new-catalog",
            "skycd.open-catalog",
            "skycd.save-catalog",
            "skycd.save-catalog-as",
            "skycd.export-catalog",
            "skycd.exit"
        ];
        var actions = vm.FileMenuItems
            .Where(item => item.Command is not null)
            .Select(item => item.BuiltInItem?.CommandId)
            .ToArray();
        Assert.Equal(expectedActions, actions);

        string[] expectedHeaders =
        [
            localization.Get(TextKeys.New),
            localization.Get(TextKeys.Open),
            localization.Get(TextKeys.Save),
            localization.Get(TextKeys.SaveAs),
            localization.Get(TextKeys.ExportFileMenu),
            localization.Get(TextKeys.Exit)
        ];
        var headers = vm.FileMenuItems
            .Where(item => item.Header != "-")
            .Select(item => item.Header)
            .ToArray();
        Assert.Equal(expectedHeaders, headers);

        Assert.DoesNotContain(
            AllMenuItems(vm),
            item => item.HotKey == "Ctrl+Shift+O" || item.InputGesture == "Ctrl+Shift+O");
    }

    [Fact]
    public void FileMenu_PinsSeparatorGroups()
    {
        var vm = CreateViewModel();

        // New | Open, Save, Save As | Export | Exit
        var separators = vm.FileMenuItems
            .Select((item, index) => (item, index))
            .Where(entry => entry.item.Header == "-")
            .Select(entry => entry.index)
            .ToArray();
        Assert.Equal([1, 5, 7], separators);

        var items = vm.FileMenuItems.ToList();
        Assert.Equal("file_export", items[6].Key);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.Exit), items[8].Header);
    }

    [Fact]
    public void FileFormatAvailability_DefaultsToEnabledBeforeHostReports()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsOpenEnabled);
        Assert.True(vm.IsSaveAsEnabled);
        Assert.True(vm.OpenCatalogCommand.CanExecute(null));
        Assert.True(vm.SaveCatalogAsCommand.CanExecute(null));
        Assert.True(FileMenuItem(vm, "skycd.open-catalog").IsEnabled);
        Assert.True(FileMenuItem(vm, "skycd.save-catalog-as").IsEnabled);
    }

    [Fact]
    public void SetFileFormatAvailability_WithoutReadableOrWritableFormats_DisablesOpenAndSaveAs()
    {
        var vm = CreateViewModel();

        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: false);

        Assert.False(vm.OpenCatalogCommand.CanExecute(null));
        Assert.False(vm.SaveCatalogAsCommand.CanExecute(null));
        Assert.False(FileMenuItem(vm, "skycd.open-catalog").IsEnabled);
        Assert.False(FileMenuItem(vm, "skycd.save-catalog-as").IsEnabled);
    }

    [Fact]
    public void SetFileFormatAvailability_WithOnlyReadableFormats_DisablesSaveAs()
    {
        var vm = CreateViewModel();

        vm.SetFileFormatAvailability(hasReadable: true, hasWritable: false);

        Assert.True(vm.OpenCatalogCommand.CanExecute(null));
        Assert.False(vm.SaveCatalogAsCommand.CanExecute(null));
        Assert.True(FileMenuItem(vm, "skycd.open-catalog").IsEnabled);
        Assert.False(FileMenuItem(vm, "skycd.save-catalog-as").IsEnabled);
    }

    [Fact]
    public void SetFileFormatAvailability_WhenFormatsReturn_ReenablesCommandsAndMenuItems()
    {
        var vm = CreateViewModel();
        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: false);

        vm.SetFileFormatAvailability(hasReadable: true, hasWritable: true);

        Assert.True(vm.OpenCatalogCommand.CanExecute(null));
        Assert.True(vm.SaveCatalogAsCommand.CanExecute(null));
        Assert.True(FileMenuItem(vm, "skycd.open-catalog").IsEnabled);
        Assert.True(FileMenuItem(vm, "skycd.save-catalog-as").IsEnabled);
    }

    [Fact]
    public void FileMenu_WithoutFilePluginContribution_HasNoSplitEntryOrDanglingSeparator()
    {
        var vm = CreateViewModel();

        Assert.DoesNotContain(vm.FileMenuItems, item => item.Key == "file_split");
        Assert.DoesNotContain(vm.FileMenuItems,
            item => item.Key is not null && item.Key.StartsWith("file_plugin_", StringComparison.Ordinal));
        for (var index = 1; index < vm.FileMenuItems.Count; index++)
        {
            Assert.False(vm.FileMenuItems[index - 1].Header == "-" && vm.FileMenuItems[index].Header == "-",
                $"File menu has adjacent separators at {index - 1} and {index}.");
        }
    }

    [Fact]
    public void FileMenu_ShowsFilePluginContributionOnlyWhileThePluginContributes()
    {
        var vm = CreateViewModel();
        var contribution = new TestMenuItem("test.catalog-command", "Catalog command", "File", 140) { Enabled = static (catalog, _) => Task.FromResult(catalog.Items.Any()) };

        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));

        var items = vm.FileMenuItems.ToList();
        var split = Assert.Single(items, item => item.Key == "file_plugin_test.catalog-command");
        Assert.Equal(contribution.Title, split.Header);
        Assert.True(split.IsEnabled);
        var splitIndex = items.IndexOf(split);
        Assert.Equal("-", items[splitIndex - 1].Header);
        Assert.Equal("-", items[splitIndex + 1].Header);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.Exit), items[splitIndex + 2].Header);

        vm.RefreshPluginMenuServices(new MenuExtensionManager([]));

        Assert.DoesNotContain(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command");
    }

    [Fact]
    public void FileMenu_FilePluginContribution_FollowsPluginAvailability()
    {
        var vm = CreateViewModel();
        var contribution = new TestMenuItem("test.catalog-command", "Catalog command", "File", 140) { Enabled = (catalog, _) => Task.FromResult(vm.IsSaveAsEnabled && catalog.Items.Any()) };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));

        vm.SetFileFormatAvailability(hasReadable: true, hasWritable: false);

        Assert.False(Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command").IsEnabled);

        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: true, hasRewritable: false);

        Assert.True(vm.IsSaveAsEnabled);
        Assert.True(Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command").IsEnabled);

        vm.SetFileFormatAvailability(hasReadable: true, hasWritable: true, hasRewritable: true);

        Assert.True(Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command").IsEnabled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("empty.scd")]
    public void FileMenu_CatalogAvailabilityCallback_IsDisabledForAnEmptyCatalog(string? path)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog([]);
        vm.CurrentCatalogPath = path;
        var contribution = new TestMenuItem("test.catalog-command", "Catalog command", "File", 140) { Enabled = static (catalog, _) => Task.FromResult(catalog.Items.Any()) };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));

        Assert.False(Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command").IsEnabled);
    }

    [Fact]
    public void FileMenu_CatalogAvailabilityCallback_IsEnabledForARealLibraryFolder()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
            [new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder }]);
        var contribution = new TestMenuItem("test.catalog-command", "Catalog command", "File", 140) { Enabled = static (catalog, _) => Task.FromResult(catalog.Items.Any()) };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));

        Assert.True(Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command").IsEnabled);
    }

    [Fact]
    public void FileMenu_CatalogAvailabilityCallback_TracksCatalogLoadingAndNewCatalog()
    {
        using var vm = CreateViewModel();
        var contribution = new TestMenuItem("test.catalog-command", "Catalog command", "File", 140) { Enabled = static (catalog, _) => Task.FromResult(catalog.Items.Any()) };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));
        var split = Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_test.catalog-command");
        Assert.True(split.IsEnabled);

        vm.BeginCatalogLoad();
        Assert.False(split.IsEnabled);

        vm.EndCatalogLoad();
        Assert.True(split.IsEnabled);

        vm.CompleteNewCatalog();
        Assert.False(split.IsEnabled);
    }

    [Fact]
    public void FileFormatAvailability_SurvivesPluginMenuRefresh()
    {
        var vm = CreateViewModel();
        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: false);

        vm.RefreshPluginMenuServices(new MenuExtensionManager([]));

        Assert.False(FileMenuItem(vm, "skycd.open-catalog").IsEnabled);
        Assert.False(FileMenuItem(vm, "skycd.save-catalog-as").IsEnabled);
        Assert.False(vm.OpenCatalogCommand.CanExecute(null));
        Assert.False(vm.SaveCatalogAsCommand.CanExecute(null));
    }

    [Fact]
    public void SaveCatalogCommand_IsUnaffectedByFileFormatAvailability()
    {
        var vm = CreateViewModel();
        vm.IsDirtyDocument = true;

        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: false);

        Assert.True(vm.SaveCatalogCommand.CanExecute(null));
    }

    [Fact]
    public void ExportCatalog_IsEnabledByDefault_AndPlacedRightAfterSaveAs()
    {
        var vm = CreateViewModel();

        var exportItem = FileMenuItem(vm, "skycd.export-catalog");
        var fileItems = vm.FileMenuItems.ToList();
        Assert.Equal("file_export", exportItem.Key);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.ExportFileMenu), exportItem.Header);
        var saveAsIndex = fileItems.IndexOf(FileMenuItem(vm, "skycd.save-catalog-as"));
        Assert.Equal("-", fileItems[saveAsIndex + 1].Header);
        Assert.Equal(saveAsIndex + 2, fileItems.IndexOf(exportItem));
        Assert.True(vm.ExportCatalogCommand.CanExecute(null));
        Assert.True(exportItem.IsEnabled);
    }

    [Fact]
    public void SetExportAvailability_TogglesExportCommandAndFileMenuItem()
    {
        var vm = CreateViewModel();
        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: false);

        Assert.True(vm.ExportCatalogCommand.CanExecute(null));
        Assert.True(FileMenuItem(vm, "skycd.export-catalog").IsEnabled);

        vm.SetExportAvailability(hasExportable: false);

        Assert.False(vm.ExportCatalogCommand.CanExecute(null));
        Assert.False(FileMenuItem(vm, "skycd.export-catalog").IsEnabled);

        vm.SetExportAvailability(hasExportable: true);

        Assert.True(vm.ExportCatalogCommand.CanExecute(null));
        Assert.True(FileMenuItem(vm, "skycd.export-catalog").IsEnabled);
    }

    [Fact]
    public void BuiltInMenuActionsUseLocalizationFromTheirContainer()
    {
        using var host = new Container();
        BuiltInUserInterfaceRegistrator.RegisterServices(host);
        using var container = host.CreateChild();
        var localizer = new LocalizationService(languageDirectory: string.Empty);
        localizer.Register("core.common", _ => "new: Create a catalog from the test container");
        localizer.Register("core.window.status", _ => "status_bar: Test status bar");
        container.RegisterInstance<ILocalizationService>(localizer);

        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
            TestCatalogEntries.Default(), container);

        Assert.Equal("Create a catalog from the test container", FileMenuItem(vm, "skycd.new-catalog").Header);
        var statusBar = Assert.Single(vm.ViewMenuItems, item => item.Key == "statusbar");
        vm.IsStatusBarVisible = !vm.IsStatusBarVisible;
        Assert.Equal("Test status bar", statusBar.Header);
    }

    [Fact]
    public async Task MenuActionsResolveTheCatalogViewModelFromTheirOwnScope()
    {
        using var services = new Container();
        services.RegisterInstance<ILocalizationService>(new LocalizationService(languageDirectory: string.Empty));
        services.RegisterDelegate<MainWindowViewModel>(_ =>
            throw new InvalidOperationException("Menu actions must resolve the catalog from their scope."));
        BuiltInUserInterfaceRegistrator.RegisterServices(services);

        using var first = MainWindowViewModel.CreateForInMemoryCatalog([], services);
        using var second = MainWindowViewModel.CreateForInMemoryCatalog([], services);
        var firstRequests = 0;
        var secondRequests = 0;
        first.AddToListRequested += (sender, _) =>
        {
            Assert.Same(first, sender);
            firstRequests++;
        };
        second.AddToListRequested += (sender, _) =>
        {
            Assert.Same(second, sender);
            secondRequests++;
        };

        await first.AddItemCommand.ExecuteAsync(null);
        await second.AddItemCommand.ExecuteAsync(null);

        Assert.Equal(1, firstRequests);
        Assert.Equal(1, secondRequests);
        Assert.Same(first.ResolveMenuAction<AddCatalogItemCommand>(), first.ResolveMenuAction<AddCatalogItemCommand>());
        var browserRename = first.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Browser);
        var treeRename = first.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Tree);
        Assert.Equal("list", browserRename.Parameter);
        Assert.Equal("tree", treeRename.Parameter);

        first.Dispose();
        await second.AddItemCommand.ExecuteAsync(null);
        Assert.Equal(2, secondRequests);
    }

    [Fact]
    public async Task MenuCommandUsesTheMenuItemsEligibilityAndExecution()
    {
        using var vm = CreateViewModel();
        var menuItem = FileMenuItem(vm, "skycd.open-catalog");
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(menuItem.Command);
        var changes = new List<bool>();
        command.CanExecuteChanged += (_, _) => changes.Add(command.CanExecute(null));
        var requestCount = 0;
        vm.OpenCatalogRequested += (_, _) => requestCount++;

        vm.SetFileFormatAvailability(hasReadable: false, hasWritable: true);
        Assert.False(command.CanExecute(null));
        await command.ExecuteAsync(null);
        Assert.Equal(0, requestCount);

        vm.SetFileFormatAvailability(hasReadable: true, hasWritable: true);
        Assert.True(command.CanExecute(null));
        await command.ExecuteAsync(null);

        Assert.Contains(false, changes);
        Assert.Contains(true, changes);
        Assert.Equal(1, requestCount);
    }

    [Fact]
    public void ExportCatalogCommand_WithSubscriber_OnlyRaisesRequest()
    {
        var vm = CreateViewModel();
        var raised = false;
        vm.ExportCatalogRequested += (_, _) => raised = true;

        vm.ExportCatalogCommand.Execute(null);

        Assert.True(raised);
        Assert.Null(vm.CurrentCatalogPath);
    }

    private static MainMenuItemViewModel FileMenuItem(MainWindowViewModel vm, string actionId)
    {
        return Assert.Single(vm.FileMenuItems, item => item.BuiltInItem?.CommandId == actionId);
    }

    [Fact]
    public void Properties_IsOfferedOnceInTopMenus_WithAltEnterShortcut()
    {
        var vm = CreateViewModel();

        var propertiesItems = FlattenMenuItems(vm.FileMenuItems)
            .Concat(FlattenMenuItems(vm.EditMenuItems))
            .Where(item => item.BuiltInItem?.CommandId == "skycd.properties")
            .ToList();

        var properties = Assert.Single(propertiesItems);
        Assert.Contains(properties, vm.EditMenuItems);
        Assert.Equal("Alt+Enter", properties.HotKey);
        Assert.Equal("Alt+Enter", properties.InputGesture);
    }

    [Fact]
    public void BuiltInMenus_ExposeSdkRootsAndPreserveMainMenuOrder()
    {
        using var vm = CreateViewModel();

        Assert.Equal(["File", "Edit", "View", "Tools", "Help"], vm.TopMenuItems.Select(menu => menu.Key));

        IPositionedMenuItem file = new FileMenu(vm);
        Assert.Empty(file.Location);
        Assert.Contains(file.Submenus, item => item.CommandId == SaveCatalogCommand.Id);

        IPositionedMenuItem browserContext = new BrowserContextMenu(vm);
        Assert.Equal(IBuiltInMenuItem.Browser, browserContext.Location);
        Assert.Contains(browserContext.Submenus, item => item.CommandId == "skycd.rename.browser");
        Assert.Contains(browserContext.Submenus, item => item.CommandId == "skycd.delete.browser");
    }

    [Fact]
    public void EditMenu_SearchPluginContributionAppearsBetweenFindAndProperties()
    {
        using var vm = CreateViewModel();
        var localization = LocalizationService.Current;
        Assert.DoesNotContain(vm.EditMenuItems, item => item.Header == localization.Get(TextKeys.AdvancedFind));

        var contribution = new TestMenuItem("test.advanced-find", "Advanced Find", "Edit.Search", 0);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));

        var items = vm.EditMenuItems;
        Assert.Equal("skycd.properties", items[^1].BuiltInItem?.CommandId);
        Assert.Equal("-", items[^2].Header);
        Assert.Equal(contribution.CommandId, items[^3].Key);
        Assert.Equal("skycd.find", items[^4].BuiltInItem?.CommandId);
        Assert.Single(items, item => item.Key == contribution.CommandId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuiltInMenuActions_RunTheirOwnSdkCallbacks(bool rename)
    {
        using var vm = CreateViewModel();
        var library = vm.TreeNodes.Single();
        var target = library.Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = target;
        vm.SelectedBrowserItems = Array.Empty<CatalogDocument>();
        vm.ActivePane = ActivePane.Browser;
        Assert.Single(vm.EditMenuItems, item => item.BuiltInItem is DeleteCatalogItemsCommand);
        var browserItem = Assert.Single(vm.BrowserContextMenuItems, item =>
            rename ? item.BuiltInItem is RenameCatalogItemCommand : item.BuiltInItem is DeleteCatalogItemsCommand);
        var treeItem = Assert.Single(vm.TreeContextMenuItems, item =>
            rename ? item.BuiltInItem is RenameCatalogItemCommand : item.BuiltInItem is DeleteCatalogItemsCommand);

        Assert.False(browserItem.Command!.CanExecute(null));
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(treeItem.Command);
        Assert.True(command.CanExecute(null));
        await command.ExecuteAsync(null);

        if (rename)
        {
            Assert.True(target.IsRenaming);
        }
        else
        {
            Assert.DoesNotContain(library.Children, node => node.Key == target.Key);
        }
    }

    [Fact]
    public async Task BuiltInMenuActions_DynamicColumnItemsUseTheirOwnSdkStateAndParameter()
    {
        using var vm = CreateViewModel();
        var catalog = new CatalogItemCollection([]);
        var name = DetailsColumnsCatalog.Find(DetailsColumnsCatalog.NameId)!;
        var size = DetailsColumnsCatalog.Find(DetailsColumnsCatalog.SizeId)!;
        IMenuItem visibility = vm.ResolveMenuAction<ToggleDetailsColumnVisibilityCommand>().ForColumn(name);
        IMenuItem sort = vm.ResolveMenuAction<SortByColumnMenuItem>().ForColumn(size, vm.IsSortBySizeChecked);

        Assert.False(await visibility.IsEnabledAsync(catalog));
        await visibility.ExecuteAsync(catalog, CancellationToken.None);
        Assert.Contains(vm.GetDetailsColumnSettings(), setting => setting.Id == name.Id && setting.IsVisible);

        Assert.True(await sort.IsEnabledAsync(catalog, []));
        await sort.ExecuteAsync(catalog, [], CancellationToken.None);
        Assert.True(vm.IsSortBySizeChecked);
    }

    [Fact]
    public void BuiltInMenuActions_KeepTheirPlacementsWhenPluginMenusRefresh()
    {
        using var vm = CreateViewModel();
        var contribution = new TestMenuItem("test.edit-action", "Plugin edit action", "Edit", 0);

        vm.RefreshPluginMenuServices(new MenuExtensionManager([new StubMenuPlugin(contribution)]));
        Assert.Contains(vm.EditMenuItems, item => item.Key == contribution.CommandId);
        Assert.Single(vm.EditMenuItems, item => item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true);

        vm.RefreshPluginMenuServices(new MenuExtensionManager([]));

        Assert.DoesNotContain(vm.EditMenuItems, item => item.Key == contribution.CommandId);
        Assert.Single(vm.EditMenuItems, item => item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true);
        AssertContextActions(vm.BrowserContextMenuItems, "list");
        AssertContextActions(vm.TreeContextMenuItems, "tree");

        void AssertContextActions(IReadOnlyList<MainMenuItemViewModel> items, string pane)
        {
            var commands = items.Where(item => item.BuiltInItem?.CommandId.StartsWith("skycd.rename.", StringComparison.Ordinal) == true
                || item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true);
            Assert.Collection(commands,
                rename =>
                {
                    Assert.StartsWith("skycd.rename.", rename.BuiltInItem?.CommandId);
                    Assert.Equal(pane, rename.CommandParameter);
                },
                delete =>
                {
                    Assert.StartsWith("skycd.delete.", delete.BuiltInItem?.CommandId);
                    Assert.Equal(pane, delete.CommandParameter);
                    Assert.Equal("Delete", delete.InputGesture);
                });
        }
    }

    [Fact]
    public void TreeContextMenu_ListsAddAndDeleteOnceWithShortcuts()
    {
        var vm = CreateViewModel();

        var add = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId == "skycd.add");
        var delete = Assert.Single(vm.TreeContextMenuItems, item => item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true);

        Assert.Equal("F2", add.HotKey);
        Assert.Equal("Delete", delete.InputGesture);
        Assert.Null(delete.HotKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteContextMenu_UsesItsOwnPaneWithMultipleBrowserItemsSelected(bool tree)
    {
        using var vm = CreateViewModel();
        var library = vm.TreeNodes.Single();
        var target = library.Children.Single(node => node.Key == "music");
        vm.SelectedTreeNode = target;
        var selected = vm.BrowserItems.Take(2).ToList();
        Assert.Equal(2, selected.Count);
        vm.SelectedBrowserItems = selected;
        vm.ActivePane = tree ? ActivePane.Browser : ActivePane.Tree;

        var menu = tree ? vm.TreeContextMenuItems : vm.BrowserContextMenuItems;
        var delete = Assert.Single(menu, item => item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true);
        Assert.Null(delete.HotKey);
        Assert.Equal("Delete", delete.InputGesture);
        Assert.Null(Assert.Single(vm.EditMenuItems, item => item.BuiltInItem?.CommandId.StartsWith("skycd.delete.", StringComparison.Ordinal) == true).HotKey);
        Assert.True(delete.Command!.CanExecute(delete.CommandParameter));

        await Assert.IsAssignableFrom<IAsyncRelayCommand>(delete.Command).ExecuteAsync(delete.CommandParameter);

        if (tree)
        {
            Assert.DoesNotContain(library.Children, node => node.Key == target.Key);
            Assert.Equal($"Deleted {target.Title}.", vm.StatusText);
        }
        else
        {
            Assert.Same(target, vm.SelectedTreeNode);
            Assert.DoesNotContain(vm.BrowserItems, selected.Contains);
        }
    }

    private static IEnumerable<MainMenuItemViewModel> AllMenuItems(MainWindowViewModel vm)
    {
        return FlattenMenuItems(vm.FileMenuItems)
            .Concat(FlattenMenuItems(vm.EditMenuItems))
            .Concat(FlattenMenuItems(vm.ViewMenuItems))
            .Concat(FlattenMenuItems(vm.ToolsMenuItems))
            .Concat(FlattenMenuItems(vm.HelpMenuItems))
            .Concat(FlattenMenuItems(vm.BrowserContextMenuItems))
            .Concat(FlattenMenuItems(vm.TreeContextMenuItems));
    }

    private static MainMenuItemViewModel SingleByKey(
        IEnumerable<MainMenuItemViewModel> items,
        string key)
    {
        return FlattenMenuItems(items).Single(item => item.Key == key);
    }

    private static IEnumerable<MainMenuItemViewModel> FlattenMenuItems(IEnumerable<MainMenuItemViewModel> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in FlattenMenuItems(item.Items))
            {
                yield return child;
            }
        }
    }

    private static MainWindowViewModel CreateViewModel()
    {
        return MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
    }

    private sealed class StubMenuPlugin(params TestMenuItem[] contributions) : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => contributions;

    }
}

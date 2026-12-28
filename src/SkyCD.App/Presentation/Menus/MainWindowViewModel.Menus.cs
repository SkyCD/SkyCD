using System;
using DryIoc;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Menus;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Menu;
using static SkyCD.Presentation.Menus.MenuItemPresentation;
using SkyCD.Presentation.Menus.Context;
using SkyCD.Presentation.Menus.Context.Browser;
using SkyCD.Presentation.Menus.Context.DetailsHeader;
using SkyCD.Presentation.Menus.Context.Tree;
using SkyCD.Presentation.Menus.Edit;
using SkyCD.Presentation.Menus.View;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private readonly IResolverContext catalogActionScope;
    internal IResolverContext MenuActionServices { get; }

    private IResolverContext OpenCatalogActionScope(IResolverContext services)
    {
        var scope = services.OpenScope(name: null, trackInParent: false);
        scope.Use(typeof(MainWindowViewModel), this);
        return scope;
    }

    internal TAction ResolveMenuAction<TAction>() where TAction : class, IBuiltInMenuItem =>
        catalogActionScope.Resolve<TAction>();

    private readonly ConditionalWeakTable<IBuiltInMenuItem, IAsyncRelayCommand> builtInMenuCommands = new();

    internal IAsyncRelayCommand GetBuiltInMenuCommand(IBuiltInMenuItem item) =>
        builtInMenuCommands.GetValue(item, action => new AsyncRelayCommand(
            token => ExecuteBuiltInMenuItemAsync(action, token), () => CanExecuteBuiltInMenuItem(action)));

    private readonly HashSet<Type> runningBuiltInActions = [];
    private readonly CancellationTokenSource builtInActionLifetime = new();

    internal bool CanExecuteBuiltInMenuItem(IBuiltInMenuItem item) =>
        CanExecuteBuiltInAction(item.GetType()) && item.CanExecuteInMenu;

    private bool CanExecuteBuiltInAction(Type actionType) =>
        !isDisposed && !runningBuiltInActions.Contains(actionType);

    private MenuCatalogSnapshot CreateBuiltInCommandCatalog() => new(() =>
        (catalogRepository is not null ? catalogRepository.GetAll() : inMemoryCatalogEntries ?? [])
        .Select(entry => ToCatalogItem(entry)).ToArray(), CurrentCatalogFormatId);

    internal Task ExecuteBuiltInMenuItemAsync(IBuiltInMenuItem item, CancellationToken cancellationToken) =>
        item.CanExecuteInMenu
            ? ExecuteBuiltInActionAsync(item.GetType(), item.IsEnabledAsync, item.ExecuteAsync, cancellationToken)
            : Task.CompletedTask;

    private async Task ExecuteBuiltInActionAsync(Type actionType,
        Func<ICatalog, IReadOnlyCollection<CatalogItem>, Task<bool>> isEnabledAsync,
        Func<ICatalog, IReadOnlyCollection<CatalogItem>, CancellationToken, Task> executeAsync,
        CancellationToken cancellationToken)
    {
        if (!CanExecuteBuiltInAction(actionType))
        {
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, builtInActionLifetime.Token);
        using var catalog = CreateBuiltInCommandCatalog();
        runningBuiltInActions.Add(actionType);
        try
        {
            NotifyBuiltInActionCommands();
            var selection = GetFeatureSelection();
            if (await isEnabledAsync(catalog, selection))
            {
                await executeAsync(catalog, selection, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            runningBuiltInActions.Remove(actionType);
            NotifyBuiltInActionCommands();
        }
    }

    private void NotifyBuiltInActionCommands()
    {
        NotifyBuiltInToolbarCommands();
        var menus = topMenuItems.Concat(browserContextMenuItems).Concat(treeContextMenuItems).Concat(detailsHeaderMenuItems);
        var commands = FlattenMenuItems(menus)
            .Where(item => item.BuiltInItem is not null)
            .Select(item => item.Command)
            .OfType<IAsyncRelayCommand>()
            .Distinct()
            .ToArray();

        foreach (var command in commands)
        {
            command.NotifyCanExecuteChanged();
        }
    }

    private void RebuildMenuItems()
    {
        topMenuItems = BuildTopMenuItems();
        ReplaceMenuItems(browserContextMenuItems, BuildContextMenuItems<BrowserContextMenu>());
        ReplaceMenuItems(treeContextMenuItems, BuildContextMenuItems<TreeContextMenu>());
        RefreshDetailsHeaderMenuItems();
    }

    private static void ReplaceMenuItems(
        ObservableCollection<MainMenuItemViewModel> target,
        IReadOnlyList<MainMenuItemViewModel> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private void RefreshDetailsHeaderMenuItems()
    {
        var menu = catalogActionScope.Resolve<DetailsHeaderMenu>();
        if (detailsHeaderMenuItems.Count == 0)
        {
            detailsHeaderMenuItems = BuildMenuRows(menu.Submenus, fromContextMenu: true);
        }

        menu.Refresh(detailsHeaderMenuItems);
    }

    internal IEnumerable<IMenuItem> GetSourceMenuCommands(string? folderId)
    {
        if (folderId is null)
        {
            yield break;
        }

        if (FindCatalogDocument(folderId) is { } folder && IsCaptureFolder(folder))
        {
            yield return MenuSeparator.Instance;
            yield return ResolveMenuAction<KeepSourceUpdatedMenuItem>().ForCapture(folder.Id, IsLiveSourceEnabled(folder));
            if (HasLiveSourceDestination(folder))
            {
                yield return ResolveMenuAction<LiveSourceDestinationMenuItem>().ForFolder(folder.Id);
            }
        }
        else if (GetLiveInternetSyncFolder(folderId) is { } internetFolder)
        {
            yield return MenuSeparator.Instance;
            yield return ResolveMenuAction<KeepSourceUpdatedMenuItem>().ForInternet(folderId,
                !HasLockedCatalogProperties && InternetSourceRefreshSettings.IsLiveSyncEnabled(internetFolder));
        }
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildTopMenuItems()
    {
        var menuItems = catalogActionScope.ResolveMany<IPositionedMenuItem>()
            .Where(menu => string.IsNullOrEmpty(menu.Location))
            .OrderBy(menu => menu.Order)
            .Select(BuildMainMenu)
            .ToList();

        var contributions = menuExtensionManager.GetMenuContributions();
        menuItems.AddRange(BuildContributedMenuItems(contributions.Where(item => string.IsNullOrEmpty(item.Location)), false));
        AttachPositionedMenuItems(menuItems, contributions.Where(item => !string.IsNullOrEmpty(item.Location) && !IsHostMenuLocation(item.Location)), false);

        return menuItems;
    }

    private MainMenuItemViewModel BuildMainMenu(IPositionedMenuItem menu) => new()
    {
        Key = menu.CommandId,
        Header = menu.Title,
        Description = menu.Description,
        Items = BuildMenuRows(menu.Submenus, menu.CommandId == "File")
    };

    private IReadOnlyList<MainMenuItemViewModel> BuildMenuRows(IEnumerable<IMenuItem> children, bool fileMenu = false, bool fromContextMenu = false)
    {
        var items = new List<MainMenuItemViewModel>();
        foreach (var child in children)
        {
            switch (child)
            {
                case MenuSeparator:
                    items.Add(Separator());
                    break;
                case IBuiltInMenuItem action:
                    items.Add(action.ToMenuItem(this));
                    break;
                case BuiltInMenuGroup group:
                    items.Add(new MainMenuItemViewModel
                    {
                        Key = string.IsNullOrEmpty(group.CommandId) ? null : group.CommandId,
                        Header = group.Title,
                        Description = group.Description,
                        IsEnabled = group.Enabled,
                        Items = BuildMenuRows(group.Submenus, fileMenu, fromContextMenu)
                    });
                    break;
                default:
                    items.AddRange(BuildContributedMenuItems([child], fromContextMenu, fileMenu));
                    break;
            }
        }

        return NormalizeMenuSeparators(items);
    }

    private static string FilePluginMenuKey(string commandId) => "file_plugin_" + commandId;

    private readonly Dictionary<IMenuItem, bool> pluginMenuEnabled = new(ReferenceEqualityComparer.Instance);
    private bool CanExecutePluginMenuContribution(IMenuItem contribution) =>
        pluginMenuEnabled.GetValueOrDefault(contribution, true);

    internal IReadOnlyList<IPositionedMenuItem> GetPluginMenuContributions(string location) =>
        menuExtensionManager.GetMenuContributions(location);

    private IReadOnlyList<MainMenuItemViewModel> BuildContributedMenuItems(IEnumerable<IMenuItem> contributions,
        bool fromContextMenu, bool fileMenu = false)
    {
        var items = new List<MainMenuItemViewModel>();
        foreach (var contribution in contributions)
        {
            if (contribution.SeparatorBefore) items.Add(Separator());
            var children = menuExtensionManager.GetSubmenus(contribution, fromContextMenu);
            items.Add(new MainMenuItemViewModel
            {
                Key = fileMenu ? FilePluginMenuKey(contribution.CommandId) : contribution.CommandId,
                Header = contribution.Title,
                Description = contribution.Description,
                Icon = contribution.GetMenuArtwork(),
                PluginItem = contribution,
                FromContextMenu = fromContextMenu,
                ToggleType = contribution is IToggleableMenuItem ? MenuItemToggleType.CheckBox : MenuItemToggleType.None,
                IsChecked = contribution is IToggleableMenuItem { IsActivated: true },
                IsEnabled = CanExecutePluginMenuContribution(contribution),
                Items = NormalizeMenuSeparators(BuildContributedMenuItems(children, fromContextMenu, fileMenu)),
                Command = children.Count > 0
                    ? null
                    : new AsyncRelayCommand(() => ExecutePluginMenuCommandAsync(contribution.CommandId, fromContextMenu))
            });
            if (contribution.SeparatorAfter) items.Add(Separator());
        }
        return items;
    }

    private long menuStateGeneration;

    internal void RefreshTopMenuState()
    {
        RefreshToolbarCommandState();
        lock (viewRefreshLock)
        {
            ApplyMenuState(topMenuItems);
            ApplyMenuState(browserContextMenuItems);
            ApplyMenuState(treeContextMenuItems);
        }
        NotifyBuiltInActionCommands();
        _ = RefreshPluginMenuStateAsync();
    }

    internal async Task RefreshPluginMenuStateAsync()
    {
        var generation = Interlocked.Increment(ref menuStateGeneration);
        var manager = menuExtensionManager;
        var menus = topMenuItems.Concat(browserContextMenuItems).Concat(treeContextMenuItems).ToArray();
        var menuItems = FlattenMenuItems(menus).Where(item => item.PluginItem is not null).ToArray();
        foreach (var menu in menuItems)
        {
            var item = menu.PluginItem!;
            var owner = manager.GetCommandOwner(item.CommandId);
            if (owner is null || isDisposed || IsCatalogLoading)
            {
                menu.IsEnabled = false;
                pluginMenuEnabled[item] = false;
                continue;
            }
            using var catalog = GetPluginCommandCatalog(owner);
            var selection = GetFeatureSelection(GetCatalogActor(owner));
            var visible = await manager.IsVisibleAsync(item, catalog, selection);
            var enabled = visible && await manager.IsEnabledAsync(item, catalog, selection);
            if (generation != menuStateGeneration || isDisposed) return;
            menu.IsVisible = visible;
            menu.IsEnabled = enabled;
            menu.IsChecked = item is IToggleableMenuItem { IsActivated: true };
            pluginMenuEnabled[item] = enabled;
        }
        if (generation != menuStateGeneration || isDisposed) return;
        UpdateSeparatorVisibility(topMenuItems);
        UpdateSeparatorVisibility(browserContextMenuItems);
        UpdateSeparatorVisibility(treeContextMenuItems);
    }

    private static void UpdateSeparatorVisibility(IEnumerable<MainMenuItemViewModel> items)
    {
        MainMenuItemViewModel? pending = null;
        var seen = false;
        foreach (var item in items)
        {
            UpdateSeparatorVisibility(item.Items);
            if (item.Header == "-")
            {
                item.IsVisible = false;
                if (seen) pending ??= item;
            }
            else if (item.IsVisible)
            {
                if (pending is not null) pending.IsVisible = true;
                pending = null;
                seen = true;
            }
        }
    }

    private void ApplyMenuState(IEnumerable<MainMenuItemViewModel> menuItems)
    {
        var byKey = FlattenMenuItems(menuItems)
            .Where(item => !string.IsNullOrWhiteSpace(item.Key))
            .GroupBy(item => item.Key!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        SetMenuChecked(byKey, "statusbar", IsStatusBarVisible);
        SetMenuChecked(byKey, "edit_find", IsQuickFilterOpen);
        SetMenuChecked(byKey, "view_tiles", IsTilesViewChecked);
        SetMenuChecked(byKey, "view_small", IsSmallIconsViewChecked);
        SetMenuChecked(byKey, "view_large", IsLargeIconsViewChecked);
        SetMenuChecked(byKey, "view_list", IsListViewChecked);
        SetMenuChecked(byKey, "view_details", IsDetailsViewChecked);
        foreach (var definition in DetailsColumnsCatalog.All)
        {
            SetMenuChecked(byKey, "sort_" + definition.Id, IsSortMode(definition.Id));
        }
        SetMenuEnabled(byKey, "edit_status", IsDeleteEnabled);
        SetMenuEnabled(byKey, "file_open", IsOpenEnabled);
        SetMenuEnabled(byKey, "file_save_as", IsSaveAsEnabled);
        SetMenuEnabled(byKey, "file_export", IsExportEnabled);
        SetMenuItems(byKey, "edit_status", BuildMenuRows(GetStatusMenuCommands()));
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

    private static void SetMenuChecked(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        bool isChecked)
    {
        if (byKey.TryGetValue(key, out var item) && item.BuiltInItem is { } action)
        {
            item.Header = action.Title;
            item.Icon = CheckedIcon(isChecked);
        }
    }

    private static void SetMenuEnabled(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        bool isEnabled)
    {
        if (byKey.TryGetValue(key, out var item))
        {
            item.IsEnabled = isEnabled;
        }
    }

    private static void SetMenuItems(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        IReadOnlyList<MainMenuItemViewModel> items)
    {
        if (byKey.TryGetValue(key, out var item))
        {
            var children = items.ToList();
            foreach (var child in item.Items.Where(child => child.PluginItem is not null))
            {
                if (child.PluginItem!.SeparatorBefore) children.Add(Separator());
                children.Add(child);
                if (child.PluginItem.SeparatorAfter) children.Add(Separator());
            }
            item.Items = NormalizeMenuSeparators(children);
        }
    }

    private static char CheckedIcon(bool isChecked)
    {
        return isChecked ? '✓' : '\u00A0';
    }

    /// <summary>
    /// Builds the Arrange submenu from the catalog so every sortable column, including contributed ones,
    /// is offered and its checkmark follows the active details sort.
    /// </summary>
    internal IReadOnlyList<IMenuItem> GetArrangeMenuCommands() =>
        DetailsColumnsCatalog.All
            .Select(definition => ResolveMenuAction<SortByColumnMenuItem>().ForColumn(definition, IsSortMode(definition.Id)))
            .ToArray();

    private IReadOnlyList<MainMenuItemViewModel> BuildContextMenuItems<TMenu>() where TMenu : BuiltInMenuRoot =>
        AttachContextMenuItems(BuildMenuRows(catalogActionScope.Resolve<TMenu>().Submenus, fromContextMenu: true));

    internal void RefreshFeatureContextMenus()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(browserContextMenuItems, BuildContextMenuItems<BrowserContextMenu>());
            ReplaceMenuItems(treeContextMenuItems, BuildContextMenuItems<TreeContextMenu>());
            OnPropertyChanged(nameof(BrowserContextMenuItems));
            OnPropertyChanged(nameof(TreeContextMenuItems));
        }
        _ = RefreshPluginMenuStateAsync();
    }

    private void RefreshTreeContextMenuItems()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(treeContextMenuItems, BuildContextMenuItems<TreeContextMenu>());
        }
        _ = RefreshPluginMenuStateAsync();
    }

    private static bool IsHostMenuLocation(string location) =>
        string.Equals(location, "Tools", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(location, "File", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(location, EditMenu.SearchLocation, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<MainMenuItemViewModel> AttachContextMenuItems(IReadOnlyList<MainMenuItemViewModel> items)
    {
        AttachPositionedMenuItems(items, menuExtensionManager.GetContextMenuContributions().Where(item => !string.IsNullOrEmpty(item.Location)), true);
        return items;
    }

    private void AttachPositionedMenuItems(IEnumerable<MainMenuItemViewModel> items,
        IEnumerable<IPositionedMenuItem> contributions, bool fromContextMenu)
    {
        var pending = contributions.ToList();
        while (pending.Count > 0)
        {
            var attached = false;
            foreach (var contribution in pending.ToArray())
            {
                var target = FlattenMenuItems(items).FirstOrDefault(item =>
                    StringComparer.OrdinalIgnoreCase.Equals(item.PluginItem?.CommandId ?? item.Key, contribution.Location));
                if (target is null) continue;
                target.Items = NormalizeMenuSeparators(target.Items.Concat(BuildContributedMenuItems([contribution], fromContextMenu)));
                pending.Remove(contribution);
                attached = true;
            }
            if (!attached) break;
        }
    }

    internal IEnumerable<IPositionedMenuItem> GetRootContextMenuContributions() =>
        menuExtensionManager.GetContextMenuContributions().Where(item => string.IsNullOrEmpty(item.Location));

    internal IReadOnlyList<IMenuItem> GetStatusMenuCommands()
    {
        var anyStatusAssigned = GetSelectedBrowserItems().Any(HasAssignedStatus);

        var statusItems = new List<IMenuItem>
        {
            ResolveMenuAction<ApplyStatusMenuItem>().ForStatus(new ApplyStatusMenuItem.Status(null, '○', anyStatusAssigned))
        };

        statusItems.AddRange(statusVariants.Select(variant =>
            ResolveMenuAction<ApplyStatusMenuItem>().ForStatus(new ApplyStatusMenuItem.Status(variant.Name,
                new StatusMenuIcon(variant.IconGlyph, variant.IconColor),
                !IsAssignedStatus(SelectedBrowserItem, variant.Name)))));

        return statusItems;
    }
}

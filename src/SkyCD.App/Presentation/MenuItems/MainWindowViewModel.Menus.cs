using System;
using SkyCD.App.DependencyInjection;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.MenuItems.Help;
using SkyCD.Presentation.MenuItems.Sources;
using SkyCD.Presentation.MenuItems.Tools;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private const string EditSearchMenuLocation = "Edit.Search";
    private IReadOnlyList<IMenuPluginCapability>? builtInMenuCapabilities;

    private readonly ConcurrentDictionary<Type, IBuiltInMenuItem> sharedMenuActions = new();

    internal BuiltInMenuActionFactory MenuActionFactory { get; }

    internal TAction CreateMenuAction<TAction>(params object[] arguments)
        where TAction : class, IBuiltInMenuItem => arguments.Length == 0
            ? (TAction)sharedMenuActions.GetOrAdd(typeof(TAction), _ => MenuActionFactory.Create<TAction>(this))
            : MenuActionFactory.Create<TAction>(this, arguments);

    private MenuExtensionManager RegisterBuiltInMenuActions(MenuExtensionManager manager) =>
        manager.WithCapabilities(builtInMenuCapabilities ??=
        [
            ..RenameMenuAction.Create(this),
            ..DeleteMenuAction.Create(this)
        ]);

    private readonly HashSet<Type> runningBuiltInMenuActions = [];
    private readonly CancellationTokenSource builtInMenuLifetime = new();

    internal bool CanExecuteBuiltInMenuItem(IBuiltInMenuItem item) =>
        !isDisposed && !runningBuiltInMenuActions.Contains(item.GetType()) && item.CanExecuteInMenu;

    internal async Task ExecuteBuiltInMenuItemAsync(IBuiltInMenuItem item, CancellationToken cancellationToken)
    {
        if (!CanExecuteBuiltInMenuItem(item))
        {
            return;
        }

        var actionType = item.GetType();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, builtInMenuLifetime.Token);
        using var catalog = new MenuCatalogSnapshot(() =>
            (catalogRepository is not null ? catalogRepository.GetAll() : inMemoryCatalogEntries ?? [])
            .Select(entry => ToCatalogItem(entry)).ToArray(), CurrentCatalogFormatId);
        runningBuiltInMenuActions.Add(actionType);
        try
        {
            NotifyBuiltInMenuCommands();
            var selection = GetFeatureSelection();
            if (await item.IsEnabledAsync(catalog, selection))
            {
                await item.ExecuteAsync(catalog, selection, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            runningBuiltInMenuActions.Remove(actionType);
            NotifyBuiltInMenuCommands();
        }
    }

    private void NotifyBuiltInMenuCommands()
    {
        var menus = topMenuItems.Concat(browserContextMenuItems).Concat(treeContextMenuItems).Concat(detailsHeaderMenuItems);
        foreach (var item in FlattenMenuItems(menus).ToArray())
        {
            if (item.BuiltInItem is not null && item.Command is IAsyncRelayCommand command)
            {
                command.NotifyCanExecuteChanged();
            }
        }
    }

    private void RebuildMenuItems()
    {
        topMenuItems = BuildTopMenuItems();
        ReplaceMenuItems(browserContextMenuItems, BuildBrowserContextMenuItems());
        ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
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
        if (detailsHeaderMenuItems.Count == 0)
        {
            var items = new List<MainMenuItemViewModel>(DetailsColumnsCatalog.All.Count + 2);
            foreach (var definition in DetailsColumnsCatalog.All)
            {
                items.Add(CreateMenuAction<DetailsColumnVisibilityMenuAction>(definition).ToMenuItem(this));
            }

            items.Add(Separator());
            items.Add(CreateMenuAction<ConfigureDetailsColumnsMenuAction>().ToMenuItem(this));
            detailsHeaderMenuItems = items;
        }

        var visibility = detailsColumnSettings.ToDictionary(
            static setting => setting.Id,
            static setting => setting.IsVisible,
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in detailsHeaderMenuItems)
        {
            if (item.BuiltInItem is ConfigureDetailsColumnsMenuAction configure)
            {
                item.Header = configure.Title;
                continue;
            }

            var definition = DetailsColumnsCatalog.Find(item.CommandParameter as string);
            if (definition is null || item.BuiltInItem is not DetailsColumnVisibilityMenuAction column)
            {
                continue;
            }

            column.UpdatePresentation(item, definition,
                visibility.TryGetValue(definition.Id, out var isVisible) && isVisible);
        }
    }

    private IEnumerable<MainMenuItemViewModel> BuildSourceMenu(string? folderId)
    {
        if (folderId is null)
        {
            yield break;
        }

        if (FindCatalogDocument(folderId) is { } folder && IsCaptureFolder(folder))
        {
            yield return Separator();
            yield return CreateMenuAction<KeepUpdatedMenuAction>(folder.Id, IsLiveSourceEnabled(folder), KeepUpdatedMenuAction.SourceKind.Capture).ToMenuItem(this);
            if (HasLiveSourceDestination(folder))
            {
                yield return CreateMenuAction<LiveSourceDestinationMenuAction>(folder.Id).ToMenuItem(this);
            }
        }
        else if (GetLiveInternetSyncFolder(folderId) is { } internetFolder)
        {
            yield return Separator();
            yield return CreateMenuAction<KeepUpdatedMenuAction>(folderId,
                !HasLockedCatalogProperties && InternetSourceRefreshSettings.IsLiveSyncEnabled(internetFolder),
                KeepUpdatedMenuAction.SourceKind.Internet).ToMenuItem(this);
        }
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildTopMenuItems()
    {
        var menuItems = new List<MainMenuItemViewModel>
        {
            new MainMenuItemViewModel
            {
                Key = "File",
                Header = LocalizationService.Current.Get(AppUiKeys.FileMenu),
                Description = LocalizationService.Current.Get("core.menu.commands.file_menu"),
                Items =
                [
                    CreateMenuAction<NewCatalogMenuAction>().ToMenuItem(this),
                    Separator(),
                    CreateMenuAction<OpenCatalogMenuAction>().ToMenuItem(this),
                    CreateMenuAction<SaveCatalogMenuAction>().ToMenuItem(this),
                    CreateMenuAction<SaveCatalogAsMenuAction>().ToMenuItem(this),
                    Separator(),
                    CreateMenuAction<ExportCatalogMenuAction>().ToMenuItem(this),
                    ..GetFilePluginMenuItems(),
                    Separator(),
                    CreateMenuAction<ExitMenuAction>().ToMenuItem(this)
                ]
            },
            new MainMenuItemViewModel
            {
                Key = "Edit",
                Header = LocalizationService.Current.Get(AppUiKeys.EditMenu),
                Description = LocalizationService.Current.Get("core.menu.commands.edit_menu"),
                Items =
                [
                    CreateMenuAction<UndoMenuAction>().ToMenuItem(this),
                    CreateMenuAction<RedoMenuAction>().ToMenuItem(this),
                    Separator(),
                    CreateMenuAction<AddMenuAction>().ToMenuItem(this),
                    ..BuildBuiltInMenuItems(IBuiltInMenuItem.Edit, false),
                    new MainMenuItemViewModel
                    {
                        Key = "edit_status",
                        Header = LocalizationService.Current.Get(TextKeys.Status),
                        Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                        IsEnabled = IsDeleteEnabled,
                        Items = BuildStatusMenuItems()
                    },
                    Separator(),
                    CreateMenuAction<FindMenuAction>().ToMenuItem(this),
                    ..BuildContributedMenuItems(menuExtensionManager.GetMenuContributions(EditSearchMenuLocation), false),
                    Separator(),
                    CreateMenuAction<PropertiesMenuAction>(true).ToMenuItem(this)
                ]
            },
            new MainMenuItemViewModel
            {
                Key = "View",
                Header = LocalizationService.Current.Get(AppUiKeys.ViewMenu),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    new MainMenuItemViewModel
                    {
                        Key = "view_toolbars",
                        Header = LocalizationService.Current.Get(AppUiKeys.Toolbars),
                        Description = LocalizationService.Current.Get("core.menu.commands.toolbars_menu"),
                        Items = BuildToolbarMenuItems()
                    },
                    CreateMenuAction<StatusBarMenuAction>().ToMenuItem(this),
                    Separator(),
                    CreateMenuAction<TilesMenuAction>().ToMenuItem(this),
                    CreateMenuAction<SmallIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<LargeIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<ListViewMenuAction>().ToMenuItem(this),
                    CreateMenuAction<DetailsViewMenuAction>().ToMenuItem(this),
                    Separator(),
                    new MainMenuItemViewModel
                    {
                        Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                        Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                        Items = BuildArrangeByMenuItems()
                    },
                    CreateMenuAction<RefreshMenuAction>(true).ToMenuItem(this)
                ]
            },
            new MainMenuItemViewModel
            {
                Key = "Tools",
                Header = LocalizationService.Current.Get(AppUiKeys.ToolsMenu),
                Description = LocalizationService.Current.Get("core.menu.commands.tools_menu"),
                Items = GetToolsMenuItems()
            },
            new MainMenuItemViewModel
            {
                Key = "Help",
                Header = LocalizationService.Current.Get(AppUiKeys.HelpMenu),
                Description = LocalizationService.Current.Get("core.menu.commands.help_menu"),
                Items =
                [
                    CreateMenuAction<ProjectWebsiteMenuAction>().ToMenuItem(this),
                    CreateMenuAction<GitHubMenuAction>().ToMenuItem(this),
                    Separator(),
                    CreateMenuAction<AboutMenuAction>().ToMenuItem(this)
                ]
            }
        };

        var contributions = menuExtensionManager.GetMenuContributions();
        menuItems.AddRange(BuildContributedMenuItems(contributions.Where(item => string.IsNullOrEmpty(item.Location)), false));
        AttachPositionedMenuItems(menuItems, contributions.Where(item => item is not IBuiltInMenuItem && !string.IsNullOrEmpty(item.Location) && !IsHostMenuLocation(item.Location)), false);

        return menuItems;
    }

    /// <summary>
    /// File-menu contributions sit in their own group after Export and before Exit. When no plugin
    /// contributes, the group is absent entirely, so the File menu keeps no separator for an empty section.
    /// </summary>
    private IReadOnlyList<MainMenuItemViewModel> GetFilePluginMenuItems()
    {
        var contributions = menuExtensionManager.GetMenuContributions("File");
        if (contributions.Count == 0)
        {
            return [];
        }

        return [Separator(), .. BuildContributedMenuItems(contributions, false, fileMenu: true)];
    }

    private static string FilePluginMenuKey(string commandId) => "file_plugin_" + commandId;

    private readonly Dictionary<IMenuItem, bool> pluginMenuEnabled = new(ReferenceEqualityComparer.Instance);
    private bool CanExecutePluginMenuContribution(IMenuItem contribution) =>
        pluginMenuEnabled.GetValueOrDefault(contribution, true);

    private IReadOnlyList<MainMenuItemViewModel> BuildBuiltInMenuItems(string location, bool fromContextMenu)
    {
        var contributions = fromContextMenu
            ? menuExtensionManager.GetContextMenuContributions()
            : menuExtensionManager.GetMenuContributions(location);
        return BuildContributedMenuItems(contributions.Where(item => item.Location == location).OfType<IBuiltInMenuItem>(), fromContextMenu);
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildContributedMenuItems(IEnumerable<IMenuItem> contributions,
        bool fromContextMenu, bool fileMenu = false)
    {
        var items = new List<MainMenuItemViewModel>();
        foreach (var contribution in contributions)
        {
            if (contribution.SeparatorBefore) items.Add(Separator());
            if (contribution is IBuiltInMenuItem builtIn)
            {
                items.Add(builtIn.ToMenuItem(this));
                if (contribution.SeparatorAfter) items.Add(Separator());
                continue;
            }

            var children = menuExtensionManager.GetSubmenus(contribution, fromContextMenu);
            items.Add(new MainMenuItemViewModel
            {
                Key = fileMenu ? FilePluginMenuKey(contribution.CommandId) : contribution.CommandId,
                Header = contribution.Title,
                Description = contribution.Description,
                Icon = contribution.Icon.Length == 0 ? null : contribution.Icon,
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

    private IReadOnlyList<MainMenuItemViewModel> GetToolsMenuItems()
    {
        var toolsMenuItems = new List<MainMenuItemViewModel>
        {
            CreateMenuAction<OptionsMenuAction>().ToMenuItem(this),
            CreateMenuAction<FillMissingDataMenuAction>().ToMenuItem(this)
        };

        // Add plugin menu contributions to Tools menu
        var menuContributions = menuExtensionManager.GetMenuContributions("Tools");
        if (menuContributions.Any())
        {
            toolsMenuItems.Add(Separator());

            toolsMenuItems.AddRange(BuildContributedMenuItems(menuContributions, false));
        }

        return NormalizeMenuSeparators(toolsMenuItems);
    }

    private static MainMenuItemViewModel Separator()
    {
        return new MainMenuItemViewModel { Header = "-" };
    }

    private static IReadOnlyList<MainMenuItemViewModel> NormalizeMenuSeparators(IEnumerable<MainMenuItemViewModel> items)
    {
        var result = new List<MainMenuItemViewModel>();
        foreach (var item in items)
        {
            if (item.Header == "-" && (result.Count == 0 || result[^1].Header == "-"))
            {
                continue;
            }

            result.Add(item);
        }

        if (result.Count > 0 && result[^1].Header == "-")
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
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
        NotifyBuiltInMenuCommands();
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
        SetMenuItems(byKey, "edit_status", BuildStatusMenuItems());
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
    private IReadOnlyList<MainMenuItemViewModel> BuildArrangeByMenuItems()
    {
        return DetailsColumnsCatalog.All
            .Select(definition => CreateMenuAction<SortByColumnMenuAction>(definition, IsSortMode(definition.Id)).ToMenuItem(this))
            .ToList();
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildBrowserContextMenuItems()
    {
        return AttachContextMenuItems(NormalizeMenuSeparators(
        [
            new MainMenuItemViewModel
            {
                Key = "edit_status",
                Header = LocalizationService.Current.Get(TextKeys.Status),
                Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                Items = BuildStatusMenuItems()
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "View",
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    CreateMenuAction<SmallIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<LargeIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<ListViewMenuAction>().ToMenuItem(this),
                    CreateMenuAction<DetailsViewMenuAction>().ToMenuItem(this),
                    CreateMenuAction<TilesMenuAction>().ToMenuItem(this)
                ]
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "Arrange",
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = BuildArrangeByMenuItems()
            },
            CreateMenuAction<RefreshMenuAction>(false).ToMenuItem(this),
            ..BuildSourceMenu(SelectedBrowserItem?.Id),
            Separator(),
            CreateMenuAction<OpenFromOriginalLocationMenuAction>(ActivePane.Browser).ToMenuItem(this),
            Separator(),
            CreateMenuAction<AddMenuAction>().ToMenuItem(this),
            ..BuildBuiltInMenuItems(IBuiltInMenuItem.Browser, true),
            Separator(),
            ..BuildFeatureMenuGroups(),
            Separator(),
            CreateMenuAction<PropertiesMenuAction>(false).ToMenuItem(this)
        ]));
    }

    internal void RefreshFeatureContextMenus()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(browserContextMenuItems, BuildBrowserContextMenuItems());
            ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
            OnPropertyChanged(nameof(BrowserContextMenuItems));
            OnPropertyChanged(nameof(TreeContextMenuItems));
        }
        _ = RefreshPluginMenuStateAsync();
    }

    private void RefreshTreeContextMenuItems()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
        }
        _ = RefreshPluginMenuStateAsync();
    }

    private static bool IsHostMenuLocation(string location) =>
        string.Equals(location, "Tools", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(location, "File", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(location, EditSearchMenuLocation, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<MainMenuItemViewModel> AttachContextMenuItems(IReadOnlyList<MainMenuItemViewModel> items)
    {
        AttachPositionedMenuItems(items, menuExtensionManager.GetContextMenuContributions().Where(item => item is not IBuiltInMenuItem && !string.IsNullOrEmpty(item.Location)), true);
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

    private IReadOnlyList<MainMenuItemViewModel> BuildFeatureMenuGroups() =>
        BuildContributedMenuItems(menuExtensionManager.GetContextMenuContributions()
            .Where(item => string.IsNullOrEmpty(item.Location)), true);

    private IReadOnlyList<MainMenuItemViewModel> BuildTreeExpansionMenuItems() =>
        SelectedTreeNode is { Children.Count: > 0 }
            ?
            [
                CreateMenuAction<ExpandMenuAction>().ToMenuItem(this),
                CreateMenuAction<CollapseMenuAction>().ToMenuItem(this),
                Separator()
            ]
            : [];

    private IReadOnlyList<MainMenuItemViewModel> BuildTreeContextMenuItems()
    {
        return AttachContextMenuItems(NormalizeMenuSeparators(
        [
            .. BuildTreeExpansionMenuItems(),
            new MainMenuItemViewModel
            {
                Key = "View",
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    CreateMenuAction<SmallIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<LargeIconsMenuAction>().ToMenuItem(this),
                    CreateMenuAction<ListViewMenuAction>().ToMenuItem(this),
                    CreateMenuAction<DetailsViewMenuAction>().ToMenuItem(this),
                    CreateMenuAction<TilesMenuAction>().ToMenuItem(this)
                ]
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "Arrange",
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = BuildArrangeByMenuItems()
            },
            CreateMenuAction<RefreshMenuAction>(false).ToMenuItem(this),
            ..BuildSourceMenu(SelectedTreeNode?.Key),
            Separator(),
            CreateMenuAction<OpenFromOriginalLocationMenuAction>(ActivePane.Tree).ToMenuItem(this),
            Separator(),
            CreateMenuAction<AddMenuAction>().ToMenuItem(this),
            ..BuildBuiltInMenuItems(IBuiltInMenuItem.Tree, true),
            Separator(),
            CreateMenuAction<CopyMenuAction>().ToMenuItem(this),
            CreateMenuAction<PasteMenuAction>().ToMenuItem(this),
            CreateMenuAction<CutMenuAction>().ToMenuItem(this),
            Separator(),
            ..BuildFeatureMenuGroups(),
            Separator(),
            CreateMenuAction<PropertiesMenuAction>(false).ToMenuItem(this)
        ]));
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildStatusMenuItems()
    {
        var anyStatusAssigned = GetSelectedBrowserItems().Any(HasAssignedStatus);

        var statusItems = new List<MainMenuItemViewModel>
        {
            CreateMenuAction<ApplyStatusMenuAction>(new ApplyStatusMenuAction.Status(null, '○', anyStatusAssigned)).ToMenuItem(this)
        };

        statusItems.AddRange(statusVariants.Select(variant =>
            CreateMenuAction<ApplyStatusMenuAction>(new ApplyStatusMenuAction.Status(variant.Name,
                new StatusMenuIcon(variant.IconGlyph, variant.IconColor),
                !IsAssignedStatus(SelectedBrowserItem, variant.Name))).ToMenuItem(this)));

        return statusItems;
    }
}

using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Catalog;

using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private IReadOnlyList<ToolbarItemDocument> toolbarEntries = ToolbarLayout.CreateDefault();

    public const string FileToolbarId = "file";
    private readonly Dictionary<string, List<ToolbarItemDocument>> pluginToolbarLayouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ToolbarButtonState> toolbarPluginCommands = [];
    private string? selectedToolbarId;
    private readonly HashSet<string> visibleToolbarIds = new(StringComparer.OrdinalIgnoreCase) { FileToolbarId };
    private readonly List<string> topToolbarIds = [];
    private readonly List<string> bottomToolbarIds = [];
    private readonly Dictionary<string, ToolbarPositionDocument> toolbarPositions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<RegisteredToolbar> PluginToolbars =>
        (catalogFeatures?.GetToolbars() ?? [])
        .Where(toolbar => !string.IsNullOrWhiteSpace(toolbar.Id)
            && !toolbar.Id.Equals(FileToolbarId, StringComparison.OrdinalIgnoreCase))
        .ToArray();

    private RegisteredToolbar? ActivePluginToolbar =>
        FindPluginToolbar(selectedToolbarId);

    private RegisteredToolbar? FindPluginToolbar(string? id) =>
        PluginToolbars.FirstOrDefault(toolbar => toolbar.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public string ActiveToolbarId => ActivePluginToolbar?.Id ?? FileToolbarId;

    public IReadOnlyList<ToolbarCustomizationTarget> CreateToolbarCustomizationTargets(
        Func<byte[]?, IImage?>? iconResolver = null)
    {
        ToolbarCustomizationTarget Target(string id, string title, IReadOnlyList<ToolbarItemDocument> defaults) =>
            new(id, title, new ToolbarCustomizationViewModel(
                GetToolbarCommands(id), GetToolbarEntries(id), defaults, iconResolver));

        return
        [
            Target(FileToolbarId, ToolbarCategory(AppUiKeys.FileMenu), ToolbarLayout.CreateDefault()),
            .. PluginToolbars.DistinctBy(toolbar => toolbar.Id, StringComparer.OrdinalIgnoreCase)
                .Select(toolbar => Target(toolbar.Id, toolbar.Title, PluginDefaultLayout(toolbar)))
        ];
    }

    public IReadOnlyList<ToolbarItemDocument> ToolbarEntries => GetToolbarEntries(ActiveToolbarId);

    public IReadOnlyList<ToolbarItemDocument> GetToolbarEntries(string id) =>
        FindPluginToolbar(id) is { } toolbar
            ? ToolbarLayout.Normalize(pluginToolbarLayouts.GetValueOrDefault(toolbar.Id),
                toolbar.Buttons.Select(button => button.CommandId).ToArray(), PluginDefaultLayout(toolbar))
            : toolbarEntries;

    public bool IsToolbarVisible(string id) => visibleToolbarIds.Contains(id);

    public IReadOnlyList<string> GetDockedToolbarIds(bool bottom)
    {
        var available = new[] { FileToolbarId }.Concat(PluginToolbars.Select(toolbar => toolbar.Id)).ToArray();
        var ordered = bottom
            ? bottomToolbarIds
            : topToolbarIds.Concat(available.Except(bottomToolbarIds, StringComparer.OrdinalIgnoreCase));
        return ordered.Intersect(available, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public ToolbarPositionDocument? GetToolbarPosition(string id) => toolbarPositions.GetValueOrDefault(id);

    public void MoveToolbar(string id, bool bottom, string? beforeId, int row = 0, double offset = 0)
    {
        topToolbarIds.AddRange(GetDockedToolbarIds(bottom: false).Except(topToolbarIds, StringComparer.OrdinalIgnoreCase));
        topToolbarIds.RemoveAll(item => StringComparer.OrdinalIgnoreCase.Equals(item, id));
        bottomToolbarIds.RemoveAll(item => StringComparer.OrdinalIgnoreCase.Equals(item, id));
        var destination = bottom ? bottomToolbarIds : topToolbarIds;
        var index = destination.FindIndex(item => StringComparer.OrdinalIgnoreCase.Equals(item, beforeId));
        destination.Insert(index < 0 ? destination.Count : index, id);
        toolbarPositions[id] = new ToolbarPositionDocument { ToolbarId = id, Row = row, Offset = offset };
        ToolbarLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private static IReadOnlyList<ToolbarItemDocument> PluginDefaultLayout(RegisteredToolbar toolbar) =>
        toolbar.Buttons.Select(button => ToolbarItemDocument.Command(button.CommandId)).ToArray();

    private IReadOnlyList<MainMenuItemViewModel> BuildToolbarMenuItems()
    {
        MainMenuItemViewModel Item(string id, string title) => new()
        {
            Header = title,
            Description = LocalizationService.Current.Format("core.menu.commands.toolbar_visibility", title),
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = IsToolbarVisible(id),
            Command = new RelayCommand(() =>
            {
                if (visibleToolbarIds.Add(id))
                {
                    selectedToolbarId = id;
                }
                else
                {
                    visibleToolbarIds.Remove(id);
                    if (StringComparer.OrdinalIgnoreCase.Equals(id, selectedToolbarId))
                    {
                        selectedToolbarId = GetDockedToolbarIds(bottom: false)
                            .Concat(GetDockedToolbarIds(bottom: true)).FirstOrDefault(IsToolbarVisible);
                    }
                }

                RefreshToolbarMenu();
                RaiseToolbarItemsChanged();
                ToolbarLayoutChanged?.Invoke(this, EventArgs.Empty);
            })
        };

        return
        [
            Item(FileToolbarId, ToolbarCategory(AppUiKeys.FileMenu)),
            .. PluginToolbars.Select(toolbar => Item(toolbar.Id, toolbar.Title))
        ];
    }

    private void RefreshToolbarMenu()
    {
        var menu = FlattenMenuItems(topMenuItems).FirstOrDefault(item => item.Key == "view_toolbars");
        if (menu is not null)
        {
            menu.Items = BuildToolbarMenuItems();
        }
    }

    private void RaiseToolbarItemsChanged()
    {
        foreach (var state in toolbarPluginCommands)
        {
            state.Generation++;
            state.Enabled = false;
            state.Command.NotifyCanExecuteChanged();
        }
        toolbarPluginCommands.Clear();
        ToolbarItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshToolbarCommandState()
    {
        foreach (var state in toolbarPluginCommands.ToArray())
        {
            _ = RefreshToolbarButtonStateAsync(state);
        }
    }

    private sealed class ToolbarButtonState(CatalogFeatureExtensionManager manager, RegisteredToolbar toolbar, IToolbarButton button)
    {
        public CatalogFeatureExtensionManager Manager { get; } = manager;
        public RegisteredToolbar Toolbar { get; } = toolbar;
        public IToolbarButton Button { get; } = button;
        public AsyncRelayCommand Command { get; set; } = null!;
        public bool Enabled { get; set; }
        public long Generation { get; set; }
    }

    private async Task RefreshToolbarButtonStateAsync(ToolbarButtonState state)
    {
        var generation = ++state.Generation;
        state.Enabled = false;
        state.Command.NotifyCanExecuteChanged();
        if (isDisposed || IsCatalogLoading || !ReferenceEquals(state.Manager, catalogFeatures)) return;

        using var catalog = GetPluginCommandCatalog(state.Toolbar.Owner);
        var selection = GetFeatureSelection(GetCatalogActor(state.Toolbar.Owner));
        var enabled = await state.Manager.IsToolbarButtonEnabledAsync(state.Toolbar, state.Button, catalog, selection);
        if (generation != state.Generation || isDisposed || IsCatalogLoading ||
            !ReferenceEquals(state.Manager, catalogFeatures)) return;

        state.Enabled = enabled;
        state.Command.NotifyCanExecuteChanged();
    }

    private async Task ExecuteToolbarButtonAsync(ToolbarButtonState state)
    {
        if (isDisposed || IsCatalogLoading || !ReferenceEquals(state.Manager, catalogFeatures)) return;
        var generation = state.Generation;
        using var catalog = GetPluginCommandCatalog(state.Toolbar.Owner);
        var selection = GetFeatureSelection(GetCatalogActor(state.Toolbar.Owner));
        if (!await state.Manager.IsToolbarButtonEnabledAsync(state.Toolbar, state.Button, catalog, selection) ||
            generation != state.Generation || isDisposed || IsCatalogLoading ||
            !ReferenceEquals(state.Manager, catalogFeatures)) return;

        await ExecutePluginCommandAsync(state.Button.CommandId, state.Toolbar.Owner, cancellationToken =>
            state.Manager.ExecuteToolbarButtonAsync(state.Toolbar, state.Button, catalog, selection, TimeSpan.FromSeconds(30),
                cancellationToken, IsPluginMenuTimeoutSuspended));
    }

    public void SaveToolbarSettings(AppOptionsDocument options)
    {
        options.Toolbar = toolbarEntries.ToList();
        options.ActiveToolbarId = selectedToolbarId;
        options.VisibleToolbarIds = visibleToolbarIds.ToList();
        options.TopToolbarIds = topToolbarIds.ToList();
        options.BottomToolbarIds = bottomToolbarIds.ToList();
        options.ToolbarPositions = toolbarPositions.Values.ToList();
        options.PluginToolbarLayouts = pluginToolbarLayouts.Select(pair => new PluginToolbarLayoutDocument
        {
            ToolbarId = pair.Key,
            Items = pair.Value.ToList()
        }).ToList();
    }

    /// <summary>Raised when the toolbar should be rebuilt, for example after a layout or language change.</summary>
    public event EventHandler? ToolbarItemsChanged;

    /// <summary>
    /// Raised when a toolbar toggle changes state, so the rendered buttons can update in place instead of
    /// rebuilding the whole toolbar.
    /// </summary>
    public event EventHandler? ToolbarStateChanged;

    private void RaiseToolbarStateChanged() => ToolbarStateChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when the user confirmed a new layout; the view persists it.</summary>
    public event EventHandler? ToolbarLayoutChanged;

    /// <summary>Restores the saved layout without persisting it back, used when a window takes over the view model.</summary>
    public void LoadToolbarLayout(IEnumerable<ToolbarItemDocument>? layout,
        string? toolbarId = null, IReadOnlyList<PluginToolbarLayoutDocument>? layouts = null,
        IReadOnlyList<string>? visibleIds = null, IReadOnlyList<string>? topIds = null, IReadOnlyList<string>? bottomIds = null,
        IReadOnlyList<ToolbarPositionDocument>? positions = null)
    {
        toolbarEntries = ToolbarLayout.Normalize(layout, ToolbarCommandIds.All);
        selectedToolbarId = toolbarId;
        visibleToolbarIds.Clear();
        visibleToolbarIds.UnionWith(visibleIds ?? [ActiveToolbarId]);
        topToolbarIds.Clear();
        topToolbarIds.AddRange(topIds ?? []);
        bottomToolbarIds.Clear();
        bottomToolbarIds.AddRange(bottomIds ?? []);
        toolbarPositions.Clear();
        foreach (var position in positions ?? [])
        {
            if (position is { Row: >= 0, Offset: >= 0 } && double.IsFinite(position.Offset)
                && !string.IsNullOrWhiteSpace(position.ToolbarId))
            {
                toolbarPositions[position.ToolbarId] = position;
            }
        }
        pluginToolbarLayouts.Clear();
        if (layouts is not null)
        {
            foreach (var saved in layouts)
            {
                pluginToolbarLayouts[saved.ToolbarId] = saved.Items.ToList();
            }
        }

        RefreshToolbarMenu();
        RaiseToolbarItemsChanged();
    }

    public void ApplyToolbarLayouts(IReadOnlyDictionary<string, IReadOnlyList<ToolbarItemDocument>> layouts)
    {
        foreach (var (id, layout) in layouts)
        {
            UpdateToolbarLayout(id, layout);
        }

        RaiseToolbarItemsChanged();
    }

    /// <summary>Applies a layout confirmed in the customization dialog.</summary>
    public void ApplyToolbarLayout(IEnumerable<ToolbarItemDocument> layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        UpdateToolbarLayout(ActiveToolbarId, layout);
        RaiseToolbarItemsChanged();
        ToolbarLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateToolbarLayout(string id, IEnumerable<ToolbarItemDocument> layout)
    {
        if (FindPluginToolbar(id) is { } toolbar)
        {
            pluginToolbarLayouts[toolbar.Id] = ToolbarLayout.Normalize(layout,
                toolbar.Buttons.Select(button => button.CommandId).ToArray(), PluginDefaultLayout(toolbar)).ToList();
        }
        else if (StringComparer.OrdinalIgnoreCase.Equals(id, FileToolbarId))
        {
            toolbarEntries = ToolbarLayout.Normalize(layout, ToolbarCommandIds.All);
        }
    }

    /// <summary>
    /// The commands the toolbar can host, grouped for the customization dialog. Labels are resolved on each
    /// call so a language change is reflected; an unavailable command simply renders disabled. Every command
    /// carries an icon so a toolbar button never falls back to text only.
    /// </summary>
    public IReadOnlyList<ToolbarCommandDescriptor> ToolbarCommands(bool trackSelection = false) =>
        GetToolbarCommands(ActiveToolbarId, trackSelection);

    public IReadOnlyList<ToolbarCommandDescriptor> GetToolbarCommands(string id, bool trackSelection = false) =>
        FindPluginToolbar(id) is { } toolbar ? BuildPluginToolbarCommands(toolbar, trackSelection) : FileToolbarCommands();

    private IReadOnlyList<ToolbarCommandDescriptor> BuildPluginToolbarCommands(RegisteredToolbar toolbar, bool trackSelection)
    {
        var features = catalogFeatures!;
        return toolbar.Buttons.Select(button =>
        {
            var state = new ToolbarButtonState(features, toolbar, button);
            var command = new AsyncRelayCommand(() => ExecuteToolbarButtonAsync(state),
                () => state.Enabled && ReferenceEquals(features, catalogFeatures));
            state.Command = command;
            if (trackSelection)
            {
                toolbarPluginCommands.Add(state);
            }
            _ = RefreshToolbarButtonStateAsync(state);

            return new ToolbarCommandDescriptor
            {
                Id = button.CommandId,
                Category = toolbar.Title,
                Label = button.Title,
                Description = button.Description,
                Icon = button.Icon,
                Command = command
            };
        }).ToArray();
    }

    private IReadOnlyList<ToolbarCommandDescriptor> FileToolbarCommands()
    {
        var file = ToolbarCategory(AppUiKeys.FileMenu);
        var edit = ToolbarCategory(AppUiKeys.EditMenu);
        var view = ToolbarCategory(AppUiKeys.ViewMenu);
        var tools = ToolbarCategory(AppUiKeys.ToolsMenu);
        return
        [
            Descriptor(ToolbarCommandIds.NewCatalog, file, TextKeys.New, NewCatalogCommand, icon: BuiltInToolbarArtwork.NewCatalog),
            Descriptor(ToolbarCommandIds.OpenCatalog, file, TextKeys.Open, OpenCatalogCommand, icon: BuiltInToolbarArtwork.OpenCatalog),
            Descriptor(ToolbarCommandIds.SaveCatalog, file, TextKeys.Save, SaveCatalogCommand, icon: BuiltInToolbarArtwork.SaveCatalog),
            Descriptor(ToolbarCommandIds.SaveCatalogAs, file, TextKeys.SaveAs, SaveCatalogAsCommand, icon: BuiltInToolbarArtwork.SaveCatalogAs),
            Descriptor(ToolbarCommandIds.Undo, edit, TextKeys.Undo, UndoCommand, icon: BuiltInToolbarArtwork.Undo),
            Descriptor(ToolbarCommandIds.Redo, edit, TextKeys.Redo, RedoCommand, icon: BuiltInToolbarArtwork.Redo),
            Descriptor(ToolbarCommandIds.AddItem, edit, TextKeys.Add, AddItemCommand, icon: BuiltInToolbarArtwork.AddItem),
            Descriptor(ToolbarCommandIds.DeleteItem, edit, TextKeys.Delete, DeleteItemCommand, icon: BuiltInToolbarArtwork.DeleteItem),
            Descriptor(ToolbarCommandIds.Properties, edit, TextKeys.Properties, OpenPropertiesCommand, icon: BuiltInToolbarArtwork.Properties),
            Descriptor(ToolbarCommandIds.ViewTiles, view, TextKeys.Tiles, SetViewModeCommand, "Tiles", BuiltInToolbarArtwork.ViewTiles,
                isToggle: true, isChecked: IsTilesViewChecked),
            Descriptor(ToolbarCommandIds.ViewSmallIcons, view, TextKeys.SmallIcons2, SetViewModeCommand, "SmallIcons", BuiltInToolbarArtwork.ViewSmallIcons,
                isToggle: true, isChecked: IsSmallIconsViewChecked),
            Descriptor(ToolbarCommandIds.ViewLargeIcons, view, TextKeys.LargeIconsMenu, SetViewModeCommand, "LargeIcons", BuiltInToolbarArtwork.ViewLargeIcons,
                isToggle: true, isChecked: IsLargeIconsViewChecked),
            Descriptor(ToolbarCommandIds.ViewList, view, TextKeys.List, SetViewModeCommand, "List", BuiltInToolbarArtwork.ViewList,
                isToggle: true, isChecked: IsListViewChecked),
            Descriptor(ToolbarCommandIds.ViewDetails, view, TextKeys.Details, SetViewModeCommand, "Details", BuiltInToolbarArtwork.ViewDetails,
                isToggle: true, isChecked: IsDetailsViewChecked),
            Descriptor(ToolbarCommandIds.StatusBar, view, TextKeys.StatusBar, ToggleStatusBarCommand, icon: BuiltInToolbarArtwork.StatusBar,
                isToggle: true, isChecked: IsStatusBarVisible),
            Descriptor(ToolbarCommandIds.Refresh, tools, TextKeys.Refresh, RefreshCommand, icon: BuiltInToolbarArtwork.Refresh),
            Descriptor(ToolbarCommandIds.Find, tools, TextKeys.Find, ToggleQuickFilterCommand, icon: BuiltInToolbarArtwork.Find,
                isToggle: true, isChecked: IsQuickFilterOpen),
            Descriptor(ToolbarCommandIds.AdvancedFind, tools, TextKeys.AdvancedFind, AdvancedFindCatalogCommand, icon: BuiltInToolbarArtwork.AdvancedFind),
            Descriptor(ToolbarCommandIds.Options, tools, AppUiKeys.Options, OpenOptionsCommand, icon: BuiltInToolbarArtwork.Options),
        ];
    }

    private static ToolbarCommandDescriptor Descriptor(
        string id,
        string category,
        string labelKey,
        System.Windows.Input.ICommand command,
        object? parameter = null,
        byte[]? icon = null,
        bool isToggle = false,
        bool isChecked = false)
    {
        return new ToolbarCommandDescriptor
        {
            Id = id,
            Category = category,
            Label = LocalizationService.Current.Get(labelKey),
            Icon = icon,
            Command = command,
            CommandParameter = parameter,
            IsToggle = isToggle,
            IsChecked = isChecked
        };
    }

    private static string ToolbarCategory(string menuKey) =>
        MnemonicText.Strip(LocalizationService.Current.Get(menuKey));
}

using SkyCD.Presentation.Localization;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.UI.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Plugins;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel : ObservableObject, IDisposable
{
    private const string PluginsSettingsCategoryId = "plugins-settings";
    private const string McpCategoryId = "mcp";
    private const int McpCategoryIndex = 2;

    private readonly HashSet<string> disabledPluginIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> pendingPluginStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILocalizationService? localizationService;
    private readonly CultureInfo? originalLanguage;
    private readonly IDisposable localizationSubscription;
    private bool isRefreshingLocalization;

    public OptionsDialogViewModel()
        : this(LocalizationService.Current)
    {
    }

    public OptionsDialogViewModel(ILocalizationService localizationService)
        : this(localizationService.GetAvailableLanguages().Select(language => language.DisplayName))
    {
        this.localizationService = localizationService;
        originalLanguage = localizationService.CurrentCulture;
        Languages.Clear();
        foreach (var language in localizationService.GetAvailableLanguages())
        {
            Languages.Add(new LanguageItem(language.DisplayName, language.Flag) { CultureCode = language.CultureCode });
        }

        selectedLanguage = Languages.FirstOrDefault(language =>
            string.Equals(language.CultureCode, originalLanguage.Name, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];
    }

    partial void OnSelectedLanguageChanged(LanguageItem value)
    {
        localizationService?.SetLanguage(value.CultureCode);
        OnPropertyChanged(nameof(PluginPrimaryActionSizingLabels));
        NotifyPluginActionChanged();
    }

    public void CompleteLanguageSelection(bool accepted)
    {
        if (!accepted && originalLanguage is not null)
        {
            localizationService?.SetCulture(originalLanguage);
        }
    }

    public OptionsDialogViewModel(IEnumerable<string> availableLanguages)
    {
        foreach (var language in availableLanguages.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Languages.Add(new LanguageItem(language, CultureFlags.ForCulture(language)));
        }

        if (Languages.Count == 0)
        {
            Languages.Add(new LanguageItem("English", CultureFlags.Unknown));
        }

        selectedLanguage = Languages[0];
        SetDetailsColumns(settings: null);
        RefreshScanLocalization();
        RefreshFilteredCategories();
        selectedSettingCategory = CurrentCategory;
        localizationSubscription = LocalizationObserver.Observe(this, static vm => vm.RefreshLocalization());
    }

    public ObservableCollection<CustomPropertyItemViewModel> CustomProperties { get; } = [];
    [ObservableProperty] private CustomPropertyItemViewModel? selectedCustomProperty;
    [ObservableProperty] private string customPropertyAlertMessage = string.Empty;
    public bool ShowCustomPropertiesSection => SelectedBuiltInIndex == 4 && IsCurrentCategoryVisibleInSearch;

    public void SetCustomProperties(IEnumerable<CustomPropertyDocument>? properties)
    {
        CustomProperties.Clear();
        foreach (var property in properties ?? [])
        {
            CustomProperties.Add(new CustomPropertyItemViewModel { Name = property.Name, DefaultValue = property.DefaultValue });
        }
        SelectedCustomProperty = CustomProperties.FirstOrDefault();
    }

    public List<CustomPropertyDocument> GetCustomProperties() => CustomProperties.Select(property =>
        new CustomPropertyDocument { Name = property.Name.Trim(), DefaultValue = property.DefaultValue }).ToList();

    [RelayCommand]
    private void AddCustomProperty()
    {
        SelectedCustomProperty = new CustomPropertyItemViewModel();
        CustomProperties.Add(SelectedCustomProperty);
    }

    [RelayCommand]
    private async Task RemoveCustomPropertyAsync(CustomPropertyItemViewModel? row)
    {
        if ((row ?? SelectedCustomProperty) is not { } candidate)
        {
            return;
        }

        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveCustomPropertyConfirm, candidate.Name)))
        {
            return;
        }

        CustomProperties.Remove(candidate);
        SelectedCustomProperty = CustomProperties.FirstOrDefault();
    }

    public ObservableCollection<OptionsPluginItem> Plugins { get; } = [];

    public ObservableCollection<OptionsPluginItem> FilteredPlugins { get; } = [];

    private OptionsPluginItem? pluginSelectionBeforeFilter;
    private bool isAutoSelectingPlugin;
    private bool pluginSelectionIsAuto;

    public ObservableCollection<LanguageItem> Languages { get; } = [];

    public ObservableCollection<OptionsSettingCategory> FilteredSettingCategories { get; } = [];
    public ObservableCollection<OptionsSidebarEntry> SidebarEntries { get; } = [];

    public void SetSettingLabelSearch(Func<string, string, bool> matchesSettingLabel)
    {
        this.matchesSettingLabel = matchesSettingLabel;
        if (!string.IsNullOrWhiteSpace(SettingsSearchText))
        {
            RefreshFilteredCategories();
            NotifySettingsVisibilityChanged();
        }
    }

    private Func<string, string, bool>? matchesSettingLabel;
    public ObservableCollection<StatusVariantItemViewModel> StatusVariants { get; } = [];

    [ObservableProperty] private string pluginPath = string.Empty;

    [ObservableProperty] private OptionsPluginItem? selectedPlugin;

    [ObservableProperty] private LanguageItem selectedLanguage;

    [ObservableProperty] private string infoMessage = string.Empty;

    [ObservableProperty] private bool dialogAccepted;

    [ObservableProperty] private int selectedTabIndex;

    [ObservableProperty] private string pluginFilterText = string.Empty;

    [ObservableProperty] private string settingsSearchText = string.Empty;

    [ObservableProperty] private OptionsSettingCategory? selectedSettingCategory;

    [ObservableProperty] private OptionsSidebarEntry? selectedSidebarEntry;

    private bool isSynchronizingSidebarSelection;
    private readonly Dictionary<string, OptionsSidebarEntry> sidebarGroups = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private int mcpPort = 8765;

    [ObservableProperty] private bool isMcpServerEnabled = true;

    [ObservableProperty] private bool isMcpStatusIconVisible = true;

    [ObservableProperty] private string mcpCopyTooltip = LocalizationService.Current.Get(TextKeys.CopyURL);

    [ObservableProperty] private string mcpAlertMessage = string.Empty;
    [ObservableProperty] private StatusVariantItemViewModel? selectedStatusVariant;
    [ObservableProperty] private string statusAlertMessage = string.Empty;

    public bool ShowStatusAlert => !string.IsNullOrWhiteSpace(StatusAlertMessage);

    public bool ShowCustomPropertyAlert => !string.IsNullOrWhiteSpace(CustomPropertyAlertMessage);

    public bool ShowMcpAlert => !string.IsNullOrWhiteSpace(McpAlertMessage);

    public IReadOnlyList<OptionsSettingCategory> SettingCategories
    {
        get
        {
            var pluginsGroup = LocalizationService.Current.Get(TextKeys.Plugins);
            // Presentation settings share one UI group. Its members stay contiguous so the sidebar
            // renders the whole group at the position of its first entry.
            var uiGroup = LocalizationService.Current.Get(AppUiKeys.UiGroup);
            List<OptionsSettingCategory> categories =
            [
                new("plugins", LocalizationService.Current.Get(AppUiKeys.PluginCatalogPage), 0,
                    Group: pluginsGroup),
                new("language", LocalizationService.Current.Get(TextKeys.Language), 1),
                new("statuses", LocalizationService.Current.Get(TextKeys.Statuses), 3),
                new("custom-properties", LocalizationService.Current.Get(AppUiKeys.CustomProperties), 4)
            ];

            if (mimeTypeRegistry is not null)
            {
                categories.Add(new(MimeTypesCategoryId, LocalizationService.Current.Get(AppUiKeys.MimeTypes)));
            }

            if (CollectionsPage is not null)
            {
                categories.Add(new(CollectionsCategoryId, LocalizationService.Current.Get(AppUiKeys.Collections),
                    CollectionsCategoryIndex));
            }

            categories.Add(new(RequiredFieldsCategoryId, LocalizationService.Current.Get(AppUiKeys.FieldsByFileType)));
            categories.Add(new(RuntimesCategoryId, LocalizationService.Current.Get(AppUiKeys.Runtimes)));

            var scanGroup = LocalizationService.Current.Get(AppUiKeys.ScanExclusions);
            categories.AddRange(
            [
                new(ScanCategoryId, LocalizationService.Current.Get(AppUiKeys.ScanSettings), ScanCategoryIndex),
                new(ScanExclusionsCategoryId, LocalizationService.Current.Get(AppUiKeys.ExclusionByAttributes),
                    ScanExclusionsCategoryIndex, Group: scanGroup),
                new(ScanRulesCategoryId, LocalizationService.Current.Get(AppUiKeys.ExclusionByScanName),
                    ScanRulesCategoryIndex, Group: scanGroup),
                new(ScanPerformanceCategoryId, LocalizationService.Current.Get(AppUiKeys.ScanConcurrencyHeader),
                    ScanPerformanceCategoryIndex),
                new(ScanCompletionCategoryId, LocalizationService.Current.Get(AppUiKeys.ScanCompletionPage),
                    ScanCompletionCategoryIndex, Group: LocalizationService.Current.Get(AppUiKeys.EventsGroup)),
                new(ScanNewItemCategoryId, LocalizationService.Current.Get(AppUiKeys.ScanNewItemPage),
                    ScanNewItemCategoryIndex, Group: LocalizationService.Current.Get(AppUiKeys.EventsGroup)),
                new("details-columns", LocalizationService.Current.Get(AppUiKeys.DetailsColumns), 7,
                    Group: uiGroup),
                new(ToolbarCategoryId, LocalizationService.Current.Get(AppUiKeys.Toolbar), ToolbarCategoryIndex,
                    Group: uiGroup)
            ]);

            // Every AI surface shares one appended group. MCP keeps its historical built-in index but is
            // appended here so the group stays below the always-present pages.
            var aiGroup = LocalizationService.Current.Get(AppUiKeys.AiGroup);
            if (IsAiDescriptionAvailable)
            {
                categories.Add(new("ai-description", LocalizationService.Current.Get(AppUiKeys.AiDescriptionShort),
                    AiDescriptionCategoryIndex, Group: aiGroup));
            }

            categories.Add(new(McpCategoryId, LocalizationService.Current.Get(TextKeys.MCP), McpCategoryIndex,
                Group: aiGroup));

            // Tool exposure applies to the MCP server itself, so the page stays available without AI plugins.
            categories.Add(new(McpToolsCategoryId, LocalizationService.Current.Get(AppUiKeys.McpTools),
                McpToolsCategoryIndex, Group: aiGroup));

            // Every plugin page is a configuration page. Data-management pages (locations, detectors, AI
            // settings) order themselves before plain settings pages through their descriptor.
            var enabledPluginIds = initialEnabledPluginIds ?? Plugins.Where(static plugin => plugin.IsEnabled)
                .Select(static plugin => plugin.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            categories.AddRange(pluginPages.Values
                .Where(page => enabledPluginIds.Contains(page.Registration.PluginId))
                .OrderBy(static page => page.Order)
                .ThenBy(page => page.Registration.PluginName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(page => page.Id, StringComparer.OrdinalIgnoreCase)
                .Select(page => new OptionsSettingCategory(
                    page.Id,
                    page.Title,
                    PluginPage: page,
                    Group: NormalizeGroup(page.Group))));

            // The settings page lives in the Plugins group; keeping it last keeps the legacy index mapping intact.
            categories.Add(new(PluginsSettingsCategoryId, LocalizationService.Current.Get(AppUiKeys.Settings),
                Group: pluginsGroup));
            return categories;
        }
    }

    private static string? NormalizeGroup(string? group) =>
        string.IsNullOrWhiteSpace(group) ? null : group.Trim();

    private OptionsSettingCategory CurrentCategory => SettingCategories[Math.Clamp(SelectedTabIndex, 0, SettingCategories.Count - 1)];
    private int SelectedBuiltInIndex => CurrentCategory.BuiltInIndex;
    public string CurrentCategoryName => CurrentCategory.Title;
    public string CurrentCategoryPath => CurrentCategory.Group is { } group
        ? $"{group}  >  {CurrentCategory.Title}"
        : CurrentCategory.Title;
    public OptionsPluginPage? SelectedPluginPage => CurrentCategory.PluginPage;
    public bool ShowPluginSettingsSection =>
        SelectedPluginPage is not null && IsCurrentCategoryVisibleInSearch;

    public bool IsCurrentCategoryVisibleInSearch =>
        string.IsNullOrWhiteSpace(SettingsSearchText) || FilteredSettingCategories.Any(category => category.Id == CurrentCategory.Id);

    public bool IsPluginsCategorySelected => SelectedBuiltInIndex == 0;

    public bool IsLanguageCategorySelected => SelectedBuiltInIndex == 1;

    public bool ShowProjectSettingsSection =>
        IsPluginsCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool ShowPluginPathSection =>
        ShowProjectSettingsSection;

    public bool ShowPluginListSection =>
        IsPluginsCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool ShowPluginActionsSection =>
        IsPluginsCategorySelected &&
        MatchesSearch("actions", "refresh", "plugin actions",
            LocalizationService.Current.Get(AppUiKeys.Actions),
            LocalizationService.Current.Get(AppUiKeys.Refresh));

    public bool ShowPluginInfoSection =>
        IsPluginsCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool ShowLanguageSection =>
        IsLanguageCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool IsMcpCategorySelected => SelectedBuiltInIndex == McpCategoryIndex;
    public bool IsStatusesCategorySelected => SelectedBuiltInIndex == 3;

    public bool ShowMcpSection =>
        IsMcpCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool ShowStatusesSection =>
        IsStatusesCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public bool HasVisibleCategoryContent =>
        ShowPluginPathSection ||
        ShowPluginListSection ||
        ShowPluginActionsSection ||
        ShowPluginInfoSection ||
        ShowLanguageSection ||
        ShowMcpSection ||
        ShowStatusesSection || ShowCustomPropertiesSection || ShowRequiredFieldsSection || ShowMimeTypesSection || ShowScanSection ||
        ShowScanExclusionsSection || ShowScanRulesSection || ShowScanCompletionSection || ShowScanNewItemSection || ShowScanPerformanceSection ||
        ShowDetailsColumnsSection || ShowToolbarSection ||
        ShowAiDescriptionSection || ShowMcpToolsSection || ShowRuntimesSection ||
        ShowPluginSettingsSection || ShowPluginsSettingsSection ||
        ShowCollectionsSection;

    public string McpBaseUrl => $"http://127.0.0.1:{McpPort}/mcp";

    public bool ShowNoSearchResults => !HasVisibleCategoryContent;

    private Func<Task>? browsePluginPath;

    public void SetPluginPathBrowser(Func<Task>? browse) => browsePluginPath = browse;

    public event EventHandler? RefreshPluginsRequested;

    public event EventHandler? ResetStatusVariantsRequested;

    [RelayCommand]
    private void AddStatusVariant()
    {
        var candidate = new StatusVariantItemViewModel
        {
            Name = LocalizationService.Current.Get(TextKeys.NewStatus),
            IconGlyph = string.Empty,
            IconColor = "#FFFFFF"
        };
        candidate.SetTypeSelected(CatalogDocumentType.Media, true);
        StatusVariants.Add(candidate);
        SelectedStatusVariant = candidate;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveStatusVariant))]
    private async Task RemoveStatusVariantAsync(StatusVariantItemViewModel? row)
    {
        if ((row ?? SelectedStatusVariant) is not { } candidate)
        {
            return;
        }

        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveStatusVariantConfirm, candidate.Name)))
        {
            return;
        }

        StatusVariants.Remove(candidate);
        SelectedStatusVariant = StatusVariants.FirstOrDefault();
    }

    [RelayCommand]
    private Task BrowsePluginPath() => browsePluginPath?.Invoke() ?? Task.CompletedTask;

    public async Task BrowsePluginPathAsync(Func<string?, Task<string?>> pickFolder)
    {
        var path = await pickFolder(ResolvePluginPathStartFolder(PluginPath));
        if (!string.IsNullOrWhiteSpace(path))
        {
            PluginPath = path;
            await CommitPluginPathAsync();
        }
    }

    [RelayCommand]
    private void RefreshPlugins()
    {
        RefreshPluginsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ResetStatusVariants()
    {
        ResetStatusVariantsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelectedPluginAuthorUrl))]
    private void OpenSelectedPluginAuthorUrl()
    {
        ExternalLinkLauncher.TryOpen(SelectedPlugin?.AuthorUrl);
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelectedPluginProjectUrl))]
    private void OpenSelectedPluginProjectUrl()
    {
        ExternalLinkLauncher.TryOpen(SelectedPlugin?.ProjectUrl);
    }

    public void ValidateCustomProperty(CustomPropertyItemViewModel row)
    {
        var name = row.Name.Trim();
        row.NameValidationMessage = string.IsNullOrEmpty(name) || CustomProperties.Any(other =>
            other != row && string.Equals(name, other.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            ? LocalizationService.Current.Get(AppUiKeys.InvalidPropertyNames)
            : string.Equals(name, KnownPropertyKeys.Rating, StringComparison.OrdinalIgnoreCase)
                ? LocalizationService.Current.Format(AppUiKeys.ReservedCustomPropertyName, KnownPropertyKeys.Rating)
                : null;
    }

    public void ValidateStatus(StatusVariantItemViewModel row)
    {
        row.IconGlyphValidationMessage = string.IsNullOrWhiteSpace(row.IconGlyph) ? LocalizationService.Current.Get(TextKeys.AllStatusItemsMustHaveAnIconSelected) : null;
    }

    public void ValidateScanRule(ScanExclusionRuleItemViewModel row)
    {
        row.PatternValidationMessage = string.IsNullOrWhiteSpace(row.Pattern) ? LocalizationService.Current.Get(TextKeys.AllRulesNeedPattern) : null;
    }

    public void ValidateAiScanExclusion(AiScanExclusionItemViewModel row)
    {
        row.MimeTypeValidationMessage = string.IsNullOrWhiteSpace(row.MimeType) ? LocalizationService.Current.Get(TextKeys.AllMimeTypesNeedValue) : null;
    }

    private void ClearCategoryValidation(string? categoryId)
    {
        switch (categoryId)
        {
            case MimeTypesCategoryId:
                ClearMimeValidation();
                break;
            case RequiredFieldsCategoryId:
                ClearRequiredFieldValidation();
                break;
            case "custom-properties":
                foreach (var row in CustomProperties)
                {
                    row.NameValidationMessage = null;
                }
                break;
            case "statuses":
                foreach (var row in StatusVariants)
                {
                    row.IconGlyphValidationMessage = null;
                }
                break;
            case "scan-rules":
                foreach (var row in ScanExclusionRules)
                {
                    row.PatternValidationMessage = null;
                }
                break;
            case "ai-description":
                foreach (var row in AiScanExclusions)
                {
                    row.MimeTypeValidationMessage = null;
                }
                break;
            case PluginsSettingsCategoryId:
                PluginPathHint = string.Empty;
                foreach (var row in PluginRepositories)
                {
                    row.Error = string.Empty;
                }
                break;
        }
    }

    private void RevealValidationCategory(string id)
    {
        if (SettingCategories.FirstOrDefault(category => category.Id == id) is not { } target)
        {
            return;
        }

        if (!FilteredSettingCategories.Any(category => category.Id == id))
        {
            SettingsSearchText = string.Empty;
        }

        SelectedSettingCategory = target;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!ValidateRuntimeSelections()) return;

        foreach (var row in CustomProperties)
        {
            ValidateCustomProperty(row);
        }

        CustomPropertyAlertMessage = CustomProperties.Select(row => row.NameValidationMessage)
            .FirstOrDefault(message => message is not null) ?? string.Empty;

        foreach (var row in StatusVariants)
        {
            ValidateStatus(row);
        }

        StatusAlertMessage = StatusVariants.Select(row => row.IconGlyphValidationMessage)
            .FirstOrDefault(message => message is not null) ?? string.Empty;

        foreach (var row in ScanExclusionRules)
        {
            ValidateScanRule(row);
        }

        ScanAlertMessage = ScanExclusionRules.Select(row => row.PatternValidationMessage)
            .FirstOrDefault(message => message is not null) ?? string.Empty;

        foreach (var row in AiScanExclusions)
        {
            ValidateAiScanExclusion(row);
        }

        AiDescriptionAlertMessage = AiScanExclusions.Select(row => row.MimeTypeValidationMessage)
            .FirstOrDefault(message => message is not null) ?? string.Empty;

        var invalidRequiredField = ValidateRequiredFieldRules();
        var invalidRepository = ValidatePluginRepositories();

        if (ShowCustomPropertyAlert)
        {
            RevealValidationCategory("custom-properties");
            return;
        }

        if (invalidRequiredField is not null)
        {
            RevealValidationCategory(RequiredFieldsCategoryId);
            SelectedRequiredFieldRow = invalidRequiredField;
            return;
        }

        if (ShowStatusAlert)
        {
            RevealValidationCategory("statuses");
            return;
        }

        if (ShowScanAlert)
        {
            RevealScanRulesPage();
            return;
        }

        if (ShowAiDescriptionAlert)
        {
            RevealValidationCategory("ai-description");
            return;
        }

        if (invalidRepository is not null)
        {
            RevealValidationCategory(PluginsSettingsCategoryId);
            SelectedPluginRepository = invalidRepository;
            return;
        }

        NormalizePluginRepositoryUrls();

        // OK commits the field like Enter does; the plugin pages below must reflect the typed folder.
        await CommitPluginPathAsync();
        if (disposed) return;
        var pluginSettings = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);
        var deferredSettings = new List<OptionsSettingCategory>();
        if (!await PreparePluginSettingsAsync(pluginSettings, deferredSettings) || disposed) return;
        if (!ValidateRuntimeSelections()) return;
        if (!SavePluginSettings(pluginSettings, () => CommitDeferredPluginSettings(deferredSettings))) return;
        if (GetChangedToolbarLayouts() is { Count: > 0 } toolbarLayouts)
        {
            ToolbarLayoutApplied?.Invoke(this, new ToolbarLayoutAppliedEventArgs { Layouts = toolbarLayouts });
        }

        DialogAccepted = true;
    }

    private bool CanOpenSelectedPluginAuthorUrl()
    {
        return ExternalLinkLauncher.IsLaunchable(SelectedPlugin?.AuthorUrl);
    }

    private bool CanOpenSelectedPluginProjectUrl()
    {
        return ExternalLinkLauncher.IsLaunchable(SelectedPlugin?.ProjectUrl);
    }

    public void SetPlugins(IEnumerable<OptionsPluginItem> plugins)
    {
        initialEnabledPluginIds = null;
        pluginSelectionBeforeFilter = null;
        var snapshot = plugins.ToArray();
        foreach (var plugin in Plugins) plugin.PropertyChanged -= OnPluginEnabledChanged;
        Plugins.Clear();
        foreach (var plugin in snapshot)
        {
            if (pendingPluginStates.TryGetValue(plugin.Id, out var enabled))
            {
                plugin.IsEnabled = enabled;
            }
            else if (disabledPluginIds.Contains(plugin.Id))
            {
                plugin.IsEnabled = false;
            }

            Plugins.Add(plugin);
        }
        foreach (var plugin in Plugins)
        {
            if (plugin.IsEnabled && plugin.RequiredPluginIds.Count > 0)
            {
                var dependencies = new List<OptionsPluginItem>();
                if (CollectPluginDependencies(plugin, dependencies, new(StringComparer.OrdinalIgnoreCase)) is not null ||
                    dependencies.Any(dependency => !dependency.IsEnabled))
                {
                    plugin.IsEnabled = false;
                }
            }

            plugin.PropertyChanged += OnPluginEnabledChanged;
        }

        RefreshCategoriesPreservingSelection();
        RefreshFilteredPlugins();
        NotifyPluginsPageChanged();
        InfoMessage = LocalizationService.Current.Format(TextKeys.LoadedPluginS, Plugins.Count);
        OnPropertyChanged(nameof(SelectedPluginDescription));
        OnPropertyChanged(nameof(HasPluginDescription));
    }

    /// <summary>Distinguishes a real plugin description from the localized placeholder in the Overview tab.</summary>
    public bool HasPluginDescription => !string.IsNullOrWhiteSpace(SelectedPlugin?.Description);

    public string SelectedPluginDescription =>
        HasPluginDescription
            ? SelectedPlugin!.Description
            : LocalizationService.Current.Get(AppUiKeys.NoPluginDescription);

    public void SetDisabledPluginIds(IEnumerable<string>? pluginIds)
    {
        disabledPluginIds.Clear();
        pendingPluginStates.Clear();
        foreach (var pluginId in (pluginIds ?? []).Where(static id => !string.IsNullOrWhiteSpace(id)))
        {
            disabledPluginIds.Add(pluginId);
        }
        foreach (var plugin in Plugins) plugin.IsEnabled = !disabledPluginIds.Contains(plugin.Id);
    }

    public void CapturePluginStates()
    {
        if (Plugins.Count == 0)
        {
            return;
        }

        disabledPluginIds.Clear();
        pendingPluginStates.Clear();
        foreach (var plugin in Plugins) pendingPluginStates[plugin.Id] = plugin.IsEnabled;
        foreach (var plugin in Plugins.Where(static plugin => !plugin.IsEnabled))
        {
            disabledPluginIds.Add(plugin.Id);
        }
    }

    public IReadOnlyList<string> GetDisabledPluginIds()
    {
        CapturePluginStates();
        return disabledPluginIds
            .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void SetStatusVariants(IEnumerable<StatusVariantDocument>? variants)
    {
        StatusVariants.Clear();
        foreach (var variant in (variants ?? [])
                     .Where(static variant => !string.IsNullOrWhiteSpace(variant.Name))
                     .Select(StatusVariantItemViewModel.FromDocument))
        {
            StatusVariants.Add(variant);
        }

        SelectedStatusVariant = StatusVariants.FirstOrDefault();
        StatusAlertMessage = string.Empty;
        RemoveStatusVariantCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<StatusVariantDocument> GetStatusVariants()
    {
        return StatusVariants
            .Select(static variant => variant.ToDocument())
            .Where(static variant => !string.IsNullOrWhiteSpace(variant.Name))
            .ToArray();
    }

    partial void OnSelectedPluginChanged(OptionsPluginItem? value)
    {
        OnPropertyChanged(nameof(SelectedInstalledMarketplacePackage));
        pluginSelectionIsAuto = isAutoSelectingPlugin;
        OnPropertyChanged(nameof(SelectedPluginDescription));
        OnPropertyChanged(nameof(HasPluginDescription));
        OpenSelectedPluginAuthorUrlCommand.NotifyCanExecuteChanged();
        OpenSelectedPluginProjectUrlCommand.NotifyCanExecuteChanged();
        if (value is not null && !pluginSelectionIsAuto) IsMarketplaceBrowseSelected = false;
        NotifySelectedPluginDetailsChanged();
    }

    partial void OnSelectedStatusVariantChanged(StatusVariantItemViewModel? value)
    {
        RemoveStatusVariantCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value < 0)
        {
            SelectedTabIndex = 0;
            return;
        }

        if (value >= SettingCategories.Count)
        {
            SelectedTabIndex = SettingCategories.Count - 1;
            return;
        }

        SelectedSettingCategory = CurrentCategory;
        NotifySettingsVisibilityChanged();
    }

    partial void OnPluginFilterTextChanged(string value)
    {
        var isEmpty = string.IsNullOrWhiteSpace(value);
        if (!isEmpty && pluginSelectionBeforeFilter is null)
        {
            pluginSelectionBeforeFilter = SelectedPlugin;
        }

        RefreshFilteredPlugins();

        if (isEmpty && pluginSelectionBeforeFilter is not null)
        {
            var snapshot = pluginSelectionBeforeFilter;
            pluginSelectionBeforeFilter = null;
            if (pluginSelectionIsAuto)
            {
                isAutoSelectingPlugin = true;
                try
                {
                    SelectedPlugin = Plugins.Contains(snapshot) ? snapshot : FilteredPlugins.FirstOrDefault();
                }
                finally
                {
                    isAutoSelectingPlugin = false;
                }
            }
        }
    }

    partial void OnSettingsSearchTextChanged(string value)
    {
        RefreshFilteredCategories();
        NotifySettingsVisibilityChanged();
    }

    partial void OnMcpPortChanged(int value)
    {
        if (value < 1)
        {
            McpPort = 1;
            return;
        }

        if (value > 65535)
        {
            McpPort = 65535;
            return;
        }

        OnPropertyChanged(nameof(McpBaseUrl));
    }

    partial void OnMcpAlertMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowMcpAlert));
    }

    partial void OnStatusAlertMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowStatusAlert));
    }

    partial void OnCustomPropertyAlertMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowCustomPropertyAlert));
    }

    private bool MatchesSearch(params string[] terms)
    {
        if (string.IsNullOrWhiteSpace(SettingsSearchText))
        {
            return true;
        }

        return terms.Any(term => term.Contains(SettingsSearchText, StringComparison.OrdinalIgnoreCase));
    }

    private bool MatchesCategorySearch(OptionsSettingCategory category)
    {
        if (MatchesSearch(category.Title) ||
            matchesSettingLabel?.Invoke(category.Id, SettingsSearchText.Trim()) == true)
        {
            return true;
        }

        // Group labels carry the expanded abbreviations ("User Interface (UI)",
        // "Artificial Intelligence (AI)") and the scan-exclusions group name, so a search
        // for that label keeps the group's pages.
        if (category.Group is { } group &&
            (IsExpandedAbbreviationGroup(group) || IsScanExclusionsGroup(group)) &&
            MatchesSearch(group))
        {
            return true;
        }

        if (category.Id == "plugins")
        {
            return MatchesSearch(
                LocalizationService.Current.Get(TextKeys.Plugins),
                LocalizationService.Current.Get(AppUiKeys.PluginFilterInstalled),
                "plugin",
                "installed");
        }

        if (category.Id == ToolbarCategoryId)
        {
            return MatchesSearch(
                LocalizationService.Current.Get(AppUiKeys.CustomizeToolbar),
                LocalizationService.Current.Get(AppUiKeys.CustomizeToolbarHint),
                LocalizationService.Current.Get(AppUiKeys.ToolbarCommands),
                LocalizationService.Current.Get(AppUiKeys.ToolbarButtons));
        }

        if (category.Id == McpToolsCategoryId)
        {
            return MatchesSearch(
                LocalizationService.Current.Get(AppUiKeys.McpTools),
                LocalizationService.Current.Get(AppUiKeys.McpServer),
                "tools",
                "exposed");
        }

        return false;
    }

    private static bool IsExpandedAbbreviationGroup(string group) =>
        string.Equals(group, LocalizationService.Current.Get(AppUiKeys.UiGroup), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(group, LocalizationService.Current.Get(AppUiKeys.AiGroup), StringComparison.OrdinalIgnoreCase);

    private static bool IsScanExclusionsGroup(string group) =>
        string.Equals(group, LocalizationService.Current.Get(AppUiKeys.ScanExclusions), StringComparison.OrdinalIgnoreCase);

    partial void OnSelectedSettingCategoryChanged(OptionsSettingCategory? oldValue, OptionsSettingCategory? newValue)
    {
        if (isRefreshingLocalization || newValue is null) return;
        if (oldValue?.Id != newValue.Id)
        {
            ClearCategoryValidation(oldValue?.Id);
        }

        if (newValue.Id == RequiredFieldsCategoryId)
        {
            RefreshRequiredFieldOptions();
        }

        var index = SettingCategories.ToList().FindIndex(category => category.Id == newValue.Id);
        if (index >= 0) SelectedTabIndex = index;
        SynchronizeSidebarSelection(newValue);
        NotifySettingsVisibilityChanged();
        if (newValue.Id == RuntimesCategoryId) _ = RefreshRuntimesAsync();
        EnsureMarketplaceSnapshot();
    }

    partial void OnSelectedSidebarEntryChanged(OptionsSidebarEntry? value)
    {
        if (isSynchronizingSidebarSelection || value is null) return;
        if (value.IsGroupHeader)
        {
            value.IsExpanded = true;
            var firstChild = SidebarEntries
                .SkipWhile(entry => !ReferenceEquals(entry, value))
                .Skip(1)
                .TakeWhile(entry => !entry.IsGroupHeader)
                .FirstOrDefault();
            if (firstChild?.Category is not { } child) return;
            isSynchronizingSidebarSelection = true;
            try { SelectedSidebarEntry = firstChild; } finally { isSynchronizingSidebarSelection = false; }
            SelectedSettingCategory = child;
            return;
        }

        if (value.Category is { } category)
        {
            SelectedSettingCategory = category;
        }
    }

    private void SynchronizeSidebarSelection(OptionsSettingCategory? category)
    {
        if (isSynchronizingSidebarSelection) return;
        var entry = category is null
            ? null
            : SidebarEntries.FirstOrDefault(item => item.Category is { } candidate && candidate.Id == category.Id);
        if (ReferenceEquals(entry, SelectedSidebarEntry)) return;
        if (entry?.Parent is { } parent) parent.IsExpanded = true;
        isSynchronizingSidebarSelection = true;
        try { SelectedSidebarEntry = entry; } finally { isSynchronizingSidebarSelection = false; }
    }

    private void RefreshLocalization()
    {
        OnPropertyChanged(nameof(SettingCategories));
        McpCopyTooltip = LocalizationService.Current.Get(TextKeys.CopyURL);
        RefreshScanLocalization();
        RefreshDetailsColumnsLocalization();
        RefreshPluginPageDescriptors();
        RefreshCategoriesPreservingSelection();
        NotifySelectedPluginDetailsChanged();
        NotifyMcpToolsLocalizationChanged();
        RefreshPluginRepositoryLocalization();
        OnPropertyChanged(nameof(InstalledSectionToggleLabel));
        OnPropertyChanged(nameof(MarketplaceSectionToggleLabel));
        NotifySettingsVisibilityChanged();
    }

    private Func<string, IReadOnlySet<string>>? installedPluginSearch;

    public void SetInstalledPluginSearch(Func<string, IReadOnlySet<string>> search)
    {
        installedPluginSearch = search;
        RefreshFilteredPlugins();
    }

    private void RefreshFilteredPlugins()
    {
        var filter = PluginFilterText.Trim();
        var matches = string.IsNullOrEmpty(filter) || Plugins.Count == 0 ? null : installedPluginSearch?.Invoke(filter);
        IEnumerable<OptionsPluginItem> matching = string.IsNullOrEmpty(filter)
            ? Plugins
            : Plugins.Where(plugin => matches?.Contains(plugin.Id) ??
                plugin.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));

        FilteredPlugins.Clear();
        foreach (var plugin in matching)
        {
            FilteredPlugins.Add(plugin);
        }

        if (SelectedPlugin is null || !FilteredPlugins.Contains(SelectedPlugin))
        {
            isAutoSelectingPlugin = true;
            try
            {
                SelectedPlugin = FilteredPlugins.FirstOrDefault();
            }
            finally
            {
                isAutoSelectingPlugin = false;
            }
        }

        OnPropertyChanged(nameof(InstalledPluginsHeader));
        OnPropertyChanged(nameof(InstalledPluginsCount));
        OnPropertyChanged(nameof(ShowInstalledPluginsEmptyState));
    }

    private void RefreshFilteredCategories()
    {
        var id = SelectedSettingCategory?.Id ?? CurrentCategory.Id;
        isRefreshingLocalization = true;
        try
        {
            FilteredSettingCategories.Clear();
            foreach (var category in SettingCategories.Where(MatchesCategorySearch))
                FilteredSettingCategories.Add(category);
        }
        finally { isRefreshingLocalization = false; }
        SelectedSettingCategory = FilteredSettingCategories.FirstOrDefault(category => category.Id == id)
                                  ?? FilteredSettingCategories.FirstOrDefault();
        RefreshSidebarEntries();
    }

    private void RefreshSidebarEntries()
    {
        var entries = new List<OptionsSidebarEntry>();
        var emittedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in FilteredSettingCategories)
        {
            if (category.Group is { } group)
            {
                if (!emittedGroups.Add(group)) continue;
                OptionsSidebarEntry header;
                if (!string.IsNullOrWhiteSpace(SettingsSearchText))
                {
                    header = new OptionsSidebarEntry(group, null);
                }
                else if (sidebarGroups.TryGetValue(group, out var existingHeader))
                {
                    header = existingHeader;
                }
                else
                {
                    header = new OptionsSidebarEntry(group, null);
                    sidebarGroups.Add(group, header);
                }
                entries.Add(header);
                entries.AddRange(FilteredSettingCategories
                    .Where(child => string.Equals(child.Group, group, StringComparison.OrdinalIgnoreCase))
                    .Select(child => new OptionsSidebarEntry(child.Title, child, header)));
            }
            else
            {
                entries.Add(new OptionsSidebarEntry(category.Title, category));
            }
        }

        SidebarEntries.Clear();
        foreach (var entry in entries) SidebarEntries.Add(entry);
        SynchronizeSidebarSelection(SelectedSettingCategory);
    }

    private void NotifySettingsVisibilityChanged()
    {
        OnPropertyChanged(nameof(SelectedPluginPage));
        OnPropertyChanged(nameof(ShowPluginSettingsSection));
        OnPropertyChanged(nameof(CurrentCategoryName));
        OnPropertyChanged(nameof(CurrentCategoryPath));
        OnPropertyChanged(nameof(IsCurrentCategoryVisibleInSearch));
        OnPropertyChanged(nameof(IsPluginsCategorySelected));
        OnPropertyChanged(nameof(IsLanguageCategorySelected));
        OnPropertyChanged(nameof(IsMcpCategorySelected));
        OnPropertyChanged(nameof(IsStatusesCategorySelected));
        OnPropertyChanged(nameof(ShowProjectSettingsSection));
        OnPropertyChanged(nameof(ShowPluginPathSection));
        OnPropertyChanged(nameof(ShowMcpSection));
        OnPropertyChanged(nameof(ShowStatusesSection));
        OnPropertyChanged(nameof(ShowCustomPropertiesSection));
        OnPropertyChanged(nameof(ShowMimeTypesSection));
        OnPropertyChanged(nameof(ShowRequiredFieldsSection));
        OnPropertyChanged(nameof(IsCollectionsCategorySelected));
        OnPropertyChanged(nameof(ShowCollectionsSection));
        OnPropertyChanged(nameof(IsDetailsColumnsCategorySelected));
        OnPropertyChanged(nameof(ShowDetailsColumnsSection));
        OnPropertyChanged(nameof(IsToolbarCategorySelected));
        OnPropertyChanged(nameof(ShowToolbarSection));
        OnPropertyChanged(nameof(ShowPluginListSection));
        OnPropertyChanged(nameof(ShowPluginActionsSection));
        OnPropertyChanged(nameof(ShowPluginInfoSection));
        OnPropertyChanged(nameof(ShowPluginViewSwitcher));
        OnPropertyChanged(nameof(ShowInstalledPluginPathSection));
        OnPropertyChanged(nameof(ShowInstalledPluginListSection));
        OnPropertyChanged(nameof(ShowInstalledPluginInfoSection));
        OnPropertyChanged(nameof(ShowMarketplaceSection));
        OnPropertyChanged(nameof(ShowMarketplaceEmptyState));
        OnPropertyChanged(nameof(ShowLanguageSection));
        OnPropertyChanged(nameof(HasVisibleCategoryContent));
        OnPropertyChanged(nameof(IsScanCategorySelected));
        OnPropertyChanged(nameof(ShowScanSection));
        OnPropertyChanged(nameof(IsScanExclusionsCategorySelected));
        OnPropertyChanged(nameof(ShowScanExclusionsSection));
        OnPropertyChanged(nameof(IsScanRulesCategorySelected));
        OnPropertyChanged(nameof(ShowScanRulesSection));
        OnPropertyChanged(nameof(IsScanCompletionCategorySelected));
        OnPropertyChanged(nameof(ShowScanCompletionSection));
        OnPropertyChanged(nameof(IsScanNewItemCategorySelected));
        OnPropertyChanged(nameof(ShowScanNewItemSection));
        OnPropertyChanged(nameof(IsScanPerformanceCategorySelected));
        OnPropertyChanged(nameof(ShowScanPerformanceSection));
        OnPropertyChanged(nameof(IsAiDescriptionCategorySelected));
        OnPropertyChanged(nameof(ShowAiDescriptionSection));
        OnPropertyChanged(nameof(ShowRuntimesSection));
        OnPropertyChanged(nameof(IsMcpToolsCategorySelected));
        OnPropertyChanged(nameof(ShowMcpToolsSection));
        OnPropertyChanged(nameof(IsPluginsSettingsCategorySelected));
        OnPropertyChanged(nameof(ShowPluginsSettingsSection));
        OnPropertyChanged(nameof(ShowNoSearchResults));
    }

    private bool CanRemoveStatusVariant(StatusVariantItemViewModel? row)
    {
        return (row ?? SelectedStatusVariant) is not null;
    }
}

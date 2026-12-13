using SkyCD.Presentation.Localization;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;
using SkyCD.Text.Formatting;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>Which section of the Options plug-ins page is visible.</summary>
public enum PluginSectionFilter
{
    All,
    Installed,
    Marketplace
}

/// <summary>
/// JetBrains-style plug-ins page: a shared search filter, an installed list with a collapsible
/// marketplace below it, an "Update All" action and a per-plugin detail pane with tabs.
/// </summary>
public partial class OptionsDialogViewModel
{
    [ObservableProperty] private string pluginSearchText = string.Empty;

    [ObservableProperty] private PluginSectionFilter pluginSectionFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstalledSectionToggleLabel))]
    private bool isInstalledSectionExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarketplaceSectionToggleLabel))]
    private bool isMarketplaceSectionExpanded;

    private bool marketplaceHasBrowseItems;

    /// <summary>Holds a section's parenthetical count open while that section is still filling its list.</summary>
    private const string PendingCount = "…";

    /// <summary>
    /// Issue #2493: a running scan owns the list area, so both section headers and their lists stay
    /// hidden until the pass settles instead of framing the spinner with empty sections.
    /// </summary>
    public bool ShowInstalledPluginSection =>
        PluginSectionFilter != PluginSectionFilter.Marketplace && !IsPluginPathScanning;

    public bool ShowMarketplacePluginSection =>
        PluginSectionFilter != PluginSectionFilter.Installed && !IsPluginPathScanning;

    public string InstalledPluginsHeader =>
        FormatSectionHeader("core.window.plugins.installed_section_header", InstalledPluginsCount, IsPluginPathScanning);

    public string MarketplacePluginsHeader =>
        FormatSectionHeader("core.window.plugins.marketplace_section_header", MarketplacePluginsCount, IsMarketplaceLoading);

    public int InstalledPluginsCount => FilteredPlugins.Count;

    public int MarketplacePluginsCount => FilteredMarketplacePlugins.Count;

    /// <summary>
    /// Suppressed while a scan runs and after one fails: the placeholder blames the filter, which neither
    /// state has earned yet. Issue #2440.
    /// </summary>
    public bool ShowInstalledPluginsEmptyState =>
        !IsPluginPathScanning && !PluginScanFailed && FilteredPlugins.Count == 0;

    public string MarketplaceSectionToggleLabel =>
        LocalizationService.Current.Get(IsMarketplaceSectionExpanded
            ? "core.window.plugins.marketplace_collapse.tooltip"
            : "core.window.plugins.marketplace_expand.tooltip");

    public string InstalledSectionToggleLabel =>
        LocalizationService.Current.Get(IsInstalledSectionExpanded
            ? "core.window.plugins.installed_collapse.tooltip"
            : "core.window.plugins.installed_expand.tooltip");

    public bool ShowMarketplacePaneEmptyState =>
        IsMarketplaceSectionExpanded && !IsMarketplaceOffline && !IsMarketplaceLoading &&
        (marketplaceCatalogIsEmpty || allMarketplaceItems.Count > 0 && !marketplaceHasBrowseItems);

    public bool ShowMarketplacePaneFilterEmptyState =>
        IsMarketplaceSectionExpanded && !IsMarketplaceOffline && !IsMarketplaceLoading &&
        marketplaceHasBrowseItems && FilteredMarketplacePlugins.Count == 0;

    public bool ShowMarketplacePaneList =>
        IsMarketplaceSectionExpanded && !IsMarketplaceOffline && FilteredMarketplacePlugins.Count > 0;

    public bool HasAvailableMarketplaceUpdates =>
        allMarketplaceItems.Any(static item => item.UpdateAvailable);

    public string SelectedPluginDetailsVersion => SelectedPlugin?.ExtendedInfo ?? string.Empty;

    public string SelectedPluginDetailsId => SelectedPlugin?.Id ?? string.Empty;

    /// <summary>Author/vendor row; the unknown-author fallback is applied when the item is built.</summary>
    public string SelectedPluginDetailsType => SelectedPlugin?.Type ?? string.Empty;

    public bool HasSelectedPluginDetailsType => !string.IsNullOrWhiteSpace(SelectedPluginDetailsType);

    public string SelectedPluginDetailsVersionNumber => SelectedPlugin?.Version ?? string.Empty;

    public bool HasSelectedPluginDetailsVersionNumber => !string.IsNullOrWhiteSpace(SelectedPluginDetailsVersionNumber);

    public string SelectedPluginDetailsSize => SelectedPlugin?.SizeBytes is { } bytes
        ? SizeFormatting.FormatBytes(bytes)
        : string.Empty;

    public bool HasSelectedPluginDetailsSize => SelectedPlugin?.SizeBytes is not null;

    public string SelectedPluginDetailsCapabilityType => SelectedPlugin?.CapabilityType ?? string.Empty;

    public bool HasSelectedPluginDetailsCapabilityType =>
        !string.IsNullOrWhiteSpace(SelectedPluginDetailsCapabilityType);

    public string SelectedPluginDetailsUpdateSource => SelectedPlugin?.UpdateSource switch
    {
        PluginUpdateSource.Marketplace => LocalizationService.Current.Get(AppUiKeys.PluginUpdatesFromMarketplace),
        PluginUpdateSource.PluginFolder => LocalizationService.Current.Get(AppUiKeys.PluginUpdatesFromPluginFolder),
        _ => string.Empty
    };

    public bool HasSelectedPluginDetailsUpdateSource => SelectedPlugin?.UpdateSource is not null;

    public bool HasSelectedPluginDetailsProjectUrl =>
        ExternalLinkLauncher.IsLaunchable(SelectedPlugin?.ProjectUrl);

    public bool HasSelectedPluginDetailsAuthorUrl =>
        ExternalLinkLauncher.IsLaunchable(SelectedPlugin?.AuthorUrl);

    public string SelectedPluginDetailsExtension => SelectedPlugin?.PrimaryExtension ?? string.Empty;

    public bool HasSelectedPluginDetailsExtension => SelectedPlugin?.PrimaryExtension is not null;

    [RelayCommand]
    private void ShowAllPluginSections() => PluginSectionFilter = PluginSectionFilter.All;

    [RelayCommand]
    private void ShowInstalledPluginsOnly() => PluginSectionFilter = PluginSectionFilter.Installed;

    [RelayCommand]
    private void ShowMarketplacePluginsOnly() => PluginSectionFilter = PluginSectionFilter.Marketplace;

    /// <summary>Rescans installed plug-ins, then force-refreshes the catalog so the update set is fresh.</summary>
    [RelayCommand(CanExecute = nameof(CanUpdateAllPlugins))]
    private async Task UpdateAllPluginsAsync()
    {
        if (!CanUseMarketplaceNetwork())
        {
            return;
        }

        RefreshPlugins();
        if (marketplaceService is null)
        {
            return;
        }

        await LoadMarketplaceAsync(forceRefresh: true);
    }

    private bool CanUpdateAllPlugins() => CanUseMarketplaceNetwork() && HasAvailableMarketplaceUpdates;

    partial void OnPluginSearchTextChanged(string value)
    {
        PluginFilterText = value;
        MarketplaceFilterText = value;
        NotifyPluginsPageChanged();
    }

    partial void OnPluginSectionFilterChanged(PluginSectionFilter value)
    {
        OnPropertyChanged(nameof(ShowInstalledPluginSection));
        OnPropertyChanged(nameof(ShowMarketplacePluginSection));
    }

    partial void OnIsMarketplaceSectionExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowMarketplacePaneEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneFilterEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneList));

        if (value)
        {
            EnsureMarketplaceSnapshot();
        }
    }

    private static string FormatSectionHeader(string key, int count, bool isPending) =>
        LocalizationService.Current.Format(
            key, isPending ? PendingCount : count.ToString(CultureInfo.CurrentCulture));

    private void NotifyPluginsPageChanged()
    {
        OnPropertyChanged(nameof(InstalledPluginsHeader));
        OnPropertyChanged(nameof(MarketplacePluginsHeader));
        OnPropertyChanged(nameof(InstalledPluginsCount));
        OnPropertyChanged(nameof(MarketplacePluginsCount));
        OnPropertyChanged(nameof(ShowInstalledPluginsEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneFilterEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneList));
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();
    }

    private void NotifySelectedPluginDetailsChanged()
    {
        OnPropertyChanged(nameof(SelectedPluginDetailsVersion));
        OnPropertyChanged(nameof(SelectedPluginDetailsId));
        OnPropertyChanged(nameof(SelectedPluginDetailsType));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsType));
        OnPropertyChanged(nameof(SelectedPluginDetailsVersionNumber));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsVersionNumber));
        OnPropertyChanged(nameof(SelectedPluginDetailsSize));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsSize));
        OnPropertyChanged(nameof(SelectedPluginDetailsCapabilityType));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsCapabilityType));
        OnPropertyChanged(nameof(SelectedPluginDetailsUpdateSource));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsUpdateSource));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsProjectUrl));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsAuthorUrl));
        OnPropertyChanged(nameof(SelectedPluginDetailsExtension));
        OnPropertyChanged(nameof(HasSelectedPluginDetailsExtension));
    }
}

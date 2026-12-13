using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.UI.Configuration;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private readonly Dictionary<string, OptionsPluginPage> pluginPages = new(StringComparer.OrdinalIgnoreCase);
    private PluginConfigurationManager? configurationManager;
    private TimeSpan pluginConfigurationTimeout = TimeSpan.FromMinutes(5);
    private bool disposed;
    private HashSet<string>? initialEnabledPluginIds;

    public void SetPluginConfigurations(PluginConfigurationManager manager, TimeSpan timeout,
        IEnumerable<string>? enabledPluginIds = null)
    {
        if (enabledPluginIds is not null)
        {
            initialEnabledPluginIds = enabledPluginIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        configurationManager = manager;
        pluginConfigurationTimeout = timeout;
        var registrations = manager.GetRegistrations(includeDisabled: true);
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var registration in registrations)
        {
            var key = OptionsPluginPage.GetCategoryId(registration.PluginId,
                registration.Descriptor.ConfigurationId);
            available.Add(key);
            if (pluginPages.TryGetValue(key, out var existing)) existing.UpdateRegistration(registration);
            else pluginPages[key] = new OptionsPluginPage(registration, manager, timeout);
        }
        foreach (var key in pluginPages.Keys.Where(key => !available.Contains(key)).ToArray())
        {
            pluginPages[key].Dispose();
            pluginPages.Remove(key);
        }
        RefreshCategoriesPreservingSelection();
    }

    public void RestoreSettingCategory(string? categoryId, int legacyTabIndex)
    {
        var category = SettingCategories.FirstOrDefault(category => category.Id == categoryId)
            ?? SettingCategories.FirstOrDefault(category => category.BuiltInIndex == legacyTabIndex)
            ?? SettingCategories[0];
        if (SelectedSettingCategory == category)
        {
            EnsureMarketplaceSnapshot();
        }
        else
        {
            SelectedSettingCategory = category;
        }
    }

    private Func<string, string, Task<bool>>? pluginDependencyPrompt;
    private readonly HashSet<OptionsPluginItem> pendingPluginDependencyPrompts = [];
    private bool applyingPluginDependencies;

    public event EventHandler<string>? PluginEnableRejected;

    public void SetPluginDependencyPrompt(Func<string, string, Task<bool>> prompt) =>
        pluginDependencyPrompt = prompt;

    private async void OnPluginEnabledChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OptionsPluginItem.IsEnabled) || sender is not OptionsPluginItem plugin)
        {
            return;
        }

        if (!applyingPluginDependencies && !plugin.IsEnabled && FindPluginThatUses(plugin) is { } dependent)
        {
            applyingPluginDependencies = true;
            plugin.IsEnabled = true;
            applyingPluginDependencies = false;
            PluginActionAlertMessage = LocalizationService.Current.Format(
                TextKeys.PluginDependencyInUse, plugin.Name, dependent.Name);
            return;
        }

        if (applyingPluginDependencies || !plugin.IsEnabled || plugin.RequiredPluginIds.Count == 0)
        {
            RefreshCategoriesPreservingSelection();
            return;
        }

        var dependencies = new List<OptionsPluginItem>();
        var unavailable = CollectPluginDependencies(plugin, dependencies, new(StringComparer.OrdinalIgnoreCase));
        var disabled = dependencies.Where(item => !item.IsEnabled).Distinct().ToArray();
        if (unavailable is null && disabled.Length == 0)
        {
            RefreshCategoriesPreservingSelection();
            return;
        }

        plugin.IsEnabled = false;
        var localization = LocalizationService.Current;
        if (unavailable is not null)
        {
            ReportPluginEnableRejection(plugin, unavailable);
            return;
        }

        if (pluginDependencyPrompt is null || !pendingPluginDependencyPrompts.Add(plugin))
        {
            return;
        }

        try
        {
            if (!await pluginDependencyPrompt(plugin.Name,
                    localization.Format(TextKeys.PluginEnableDependencies, plugin.Name,
                        string.Join(", ", disabled.Select(item => item.Name)))) || disposed || !Plugins.Contains(plugin))
            {
                return;
            }
        }
        finally
        {
            pendingPluginDependencyPrompts.Remove(plugin);
        }

        dependencies.Clear();
        unavailable = CollectPluginDependencies(plugin, dependencies, new(StringComparer.OrdinalIgnoreCase));
        if (unavailable is not null)
        {
            ReportPluginEnableRejection(plugin, unavailable);
            return;
        }

        var stillDisabled = dependencies.Where(item => !item.IsEnabled).Distinct().ToArray();
        if (stillDisabled.Except(disabled).Any())
        {
            return;
        }

        applyingPluginDependencies = true;
        try
        {
            foreach (var dependency in stillDisabled)
            {
                dependency.IsEnabled = true;
            }

            plugin.IsEnabled = true;
            PluginActionAlertMessage = string.Empty;
        }
        finally
        {
            applyingPluginDependencies = false;
        }
    }

    private void ReportPluginEnableRejection(OptionsPluginItem plugin, string dependency)
    {
        var message = LocalizationService.Current.Format(TextKeys.PluginDependencyUnavailable, plugin.Name, dependency);
        PluginActionAlertMessage = message;
        PluginEnableRejected?.Invoke(this, message);
    }

    private OptionsPluginItem? FindPluginThatUses(OptionsPluginItem provider) =>
        Plugins.FirstOrDefault(consumer => consumer.IsEnabled && Uses(provider, consumer));

    private static bool Uses(OptionsPluginItem provider, OptionsPluginItem consumer) =>
        consumer.RequiredPluginIds.Contains(provider.Id, StringComparer.OrdinalIgnoreCase);

    private string? CollectPluginDependencies(OptionsPluginItem plugin,
        List<OptionsPluginItem> dependencies, HashSet<string> visiting)
    {
        if (!visiting.Add(plugin.Id))
        {
            return plugin.Name;
        }

        foreach (var id in plugin.RequiredPluginIds)
        {
            var dependency = Plugins.FirstOrDefault(item => item.IsAvailable &&
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (dependency is null)
            {
                return id;
            }

            var unavailable = CollectPluginDependencies(dependency, dependencies, visiting);
            if (unavailable is not null)
            {
                return unavailable;
            }

            dependencies.Add(dependency);
        }

        visiting.Remove(plugin.Id);
        return null;
    }

    private void RefreshCategoriesPreservingSelection(string? selectedId = null)
    {
        selectedId ??= SelectedSettingCategory?.Id;
        OnPropertyChanged(nameof(SettingCategories));
        var categories = SettingCategories;
        var index = categories.ToList().FindIndex(category => category.Id == selectedId);
        // Never reinterpret a removed category's index as a different plugin.
        SelectedTabIndex = index >= 0 ? index : 0;
        SelectedSettingCategory = categories[SelectedTabIndex];
        if (selectedId is not null && index < 0) SettingsSearchText = string.Empty;
        RefreshFilteredCategories();
        NotifySettingsVisibilityChanged();
    }

    private async Task<bool> PreparePluginSettingsAsync(
        Dictionary<string, IReadOnlyDictionary<string, string?>> settings, List<OptionsSettingCategory> deferred)
    {
        foreach (var category in SettingCategories.Where(category => category.PluginPage?.IsVisited == true).ToArray())
        {
            var page = category.PluginPage!;
            var preparation = await page.PrepareAsync();
            if (disposed || preparation is null) return false;
            switch (preparation.Status)
            {
                case PluginPageSaveStatus.Unavailable:
                    continue;
                case PluginPageSaveStatus.Rejected:
                    SettingsSearchText = string.Empty;
                    SelectedSettingCategory = category;
                    return false;
                default:
                    MergePluginPageSettings(settings, page, preparation.Settings!);
                    if (page.Content is IDeferredPluginSettings) deferred.Add(category);
                    break;
            }
        }
        return true;
    }

    private static void MergePluginPageSettings(
        Dictionary<string, IReadOnlyDictionary<string, string?>> settings,
        OptionsPluginPage page,
        IReadOnlyDictionary<string, string?> accepted)
    {
        var pluginId = page.Registration.PluginId;
        if (!settings.TryGetValue(pluginId, out var previous))
        {
            settings[pluginId] = accepted;
            return;
        }

        // Each draft is loaded independently. Apply only changes relative to this draft's own baseline
        // so an unchanged value does not replace an edit accepted from another page.
        var merged = new Dictionary<string, string?>(previous, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in accepted)
        {
            if (!page.InitialSettings.TryGetValue(key, out var initialValue) || value != initialValue)
            {
                merged[key] = value;
            }
        }

        foreach (var key in page.InitialSettings.Keys)
        {
            if (!accepted.ContainsKey(key))
            {
                merged.Remove(key);
            }
        }

        settings[pluginId] = merged;
    }

    private bool CommitDeferredPluginSettings(List<OptionsSettingCategory> deferred)
    {
        foreach (var category in deferred.OrderBy(static category =>
                     (category.PluginPage?.Content as IDeferredPluginSettings)?.CommitOrder ?? 0))
        {
            var page = category.PluginPage!;
            if (page.Content is IDeferredPluginSettings settings && settings.CommitPreparedSettings() is { } error)
            {
                page.Error = error;
                SettingsSearchText = string.Empty;
                SelectedSettingCategory = category;
                return false;
            }
        }

        return true;
    }

    private bool SavePluginSettings(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings,
        Func<bool> commitDeferredSettings)
    {
        try
        {
            return configurationManager is null
                ? commitDeferredSettings()
                : configurationManager.SaveSettings(settings, commitDeferredSettings);
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "configure", exception);
            var affected = SettingCategories.FirstOrDefault(category => category.PluginPage is { } page && settings.ContainsKey(page.Registration.PluginId));
            if (affected?.PluginPage is { } page)
            {
                page.Error = LocalizationService.Current.Format(TextKeys.PluginConfigurationSaveFailed, page.Registration.PluginName);
                SettingsSearchText = string.Empty;
                SelectedSettingCategory = affected;
            }
            return false;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        localizationSubscription.Dispose();
        foreach (var plugin in Plugins) plugin.PropertyChanged -= OnPluginEnabledChanged;
        foreach (var page in pluginPages.Values) page.Dispose();
        pluginPages.Clear();
        DisposePluginPathScan();
        CollectionsPage?.StopWatchingCatalogChanges();
        DisposeMarketplace();
    }

    /// <summary>Re-reads page descriptors so a language change inside Options retranslates their sidebar entries.</summary>
    private void RefreshPluginPageDescriptors()
    {
        if (configurationManager is not null) SetPluginConfigurations(configurationManager, pluginConfigurationTimeout);
    }
}

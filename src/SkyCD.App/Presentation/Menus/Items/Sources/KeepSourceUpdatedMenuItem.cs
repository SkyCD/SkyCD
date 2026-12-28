using SkyCD.SDK.Database.Catalog.Properties;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Documents;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Avalonia.Controls;

namespace SkyCD.Presentation.Menus.Items.Sources;

internal sealed class KeepSourceUpdatedMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.keep-updated", AppUiKeys.InternetSourceKeepUpdated, "skycd.tree", localizer), IContextualMenuItem
{
    private string? descriptionKey;
    private string folderId = string.Empty;
    private bool isChecked;
    private Func<Task>? toggle;

    public override bool CanExecuteInMenu => toggle is not null;
    public override bool Checked => isChecked;
    public override string? Description => descriptionKey is null ? null : Localizer.Get(descriptionKey);
    public override object? Parameter => folderId;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return toggle?.Invoke() ?? Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal KeepSourceUpdatedMenuItem ForCapture(string id, bool enabled) =>
        Bind(id, enabled, "core.menu.commands.capture_pause", () =>
        {
            ToggleCapture(id);
            return Task.CompletedTask;
        });

    internal KeepSourceUpdatedMenuItem ForInternet(string id, bool enabled) =>
        Bind(id, enabled, "core.menu.commands.internet_source_refresh", () => ToggleInternetAsync(id));

    internal void ToggleCapture(string id)
    {
        if (catalogViewModel.CatalogStorage is not { } repository || !catalogViewModel.IsCaptureCatalogOpen)
        {
            return;
        }

        var liveSourceChanged = false;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(id) is not { } folder || !MainWindowViewModel.IsCaptureFolder(folder))
            {
                return;
            }

            SetLiveSourceEnabled(folder, !MainWindowViewModel.IsLiveSourceEnabled(folder));
            repository.Save(folder.Id, folder);
            liveSourceChanged = folder.Properties.ContainsKey(CatalogItemProjection.SourceTypeProperty);
            catalogViewModel.MarkCatalogEdited(isUndoRecorded: false);
        });
        if (liveSourceChanged)
        {
            catalogViewModel.NotifyLiveSourceFoldersChanged();
        }

        catalogViewModel.RefreshFeatureContextMenus();
    }

    internal async Task ToggleInternetAsync(string id)
    {
        var wasLocked = catalogViewModel.HasLockedCatalogProperties;
        if (wasLocked && (catalogViewModel.UnlockCatalogPropertiesAsync is null || !await catalogViewModel.UnlockCatalogPropertiesAsync()))
        {
            return;
        }

        if (catalogViewModel.GetLiveInternetSyncFolder(id) is { } liveFolder)
        {
            SetLiveSourceEnabled(liveFolder, wasLocked || !InternetSourceRefreshSettings.IsLiveSyncEnabled(liveFolder));
            SaveInternetSourceSettings(liveFolder);
            catalogViewModel.NotifyLiveSourceFoldersChanged();
        }
        else if (catalogViewModel.GetInternetSource(id) is { } folder)
        {
            folder.Properties[InternetSourceRefreshSettings.EnabledKey] = wasLocked || !InternetSourceRefreshSettings.IsEnabled(folder);
            SaveInternetSourceSettings(folder);
        }
    }

    private KeepSourceUpdatedMenuItem Bind(string id, bool enabled, string helpKey, Func<Task> toggleUpdate)
    {
        folderId = id;
        isChecked = enabled;
        descriptionKey = helpKey;
        toggle = toggleUpdate;
        return this;
    }

    private void SaveInternetSourceSettings(CatalogDocument folder)
    {
        catalogViewModel.PersistCatalogDocument(folder);
        catalogViewModel.MarkCatalogEdited(isUndoRecorded: false);
        catalogViewModel.RefreshFeatureContextMenus();
    }

    private static void SetLiveSourceEnabled(CatalogDocument folder, bool enabled)
    {
        var configuration = new Dictionary<string, object?>(
            CatalogItemProjection.ReadSourceConfigurationFields(folder), StringComparer.Ordinal)
        {
            ["isEnabled"] = enabled
        };
        folder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
    }
}

using SkyCD.SDK.Database.Catalog.Properties;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Catalog.Scope;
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

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class KeepUpdatedMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.keep-updated", AppUiKeys.InternetSourceKeepUpdated, localizer), IContextualMenuItem
{
    private string folderId = string.Empty;
    private bool isChecked;
    private SourceKind sourceKind;

    internal KeepUpdatedMenuAction ForSource(string id, bool enabled, SourceKind kind)
    {
        folderId = id;
        isChecked = enabled;
        sourceKind = kind;
        return this;
    }

    internal enum SourceKind
    {
        Capture,
        Internet
    }

    public override string? Description => Localizer.Get(sourceKind == SourceKind.Capture
        ? "core.menu.commands.capture_pause"
        : "core.menu.commands.internet_source_refresh");
    public override object? Parameter => folderId;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sourceKind == SourceKind.Capture)
        {
            ToggleCapture();
            return Task.CompletedTask;
        }

        return ToggleInternetAsync();
    }
    internal void ToggleCapture()
    {
        if (catalogViewModel.CatalogStorage is not { } repository || !catalogViewModel.IsCaptureCatalogOpen)
        {
            return;
        }

        var liveSourceChanged = false;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(folderId) is not { } folder || !MainWindowViewModel.IsCaptureFolder(folder))
            {
                return;
            }

            var configuration = new Dictionary<string, object?>(CatalogItemProjection.ReadSourceConfigurationFields(folder), StringComparer.Ordinal)
            {
                ["isEnabled"] = !MainWindowViewModel.IsLiveSourceEnabled(folder)
            };
            folder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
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

    internal async Task ToggleInternetAsync()
    {
        var wasLocked = catalogViewModel.HasLockedCatalogProperties;
        if (wasLocked && (catalogViewModel.UnlockCatalogPropertiesAsync is null || !await catalogViewModel.UnlockCatalogPropertiesAsync()))
        {
            return;
        }

        if (catalogViewModel.GetLiveInternetSyncFolder(folderId) is { } liveFolder)
        {
            var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(liveFolder);
            var configuration = new Dictionary<string, object?>(CatalogItemProjection.ReadSourceConfigurationFields(liveFolder), StringComparer.Ordinal)
            {
                ["isEnabled"] = wasLocked || !enabled
            };
            liveFolder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
            catalogViewModel.PersistCatalogDocument(liveFolder);
            catalogViewModel.MarkCatalogEdited(isUndoRecorded: false);
            catalogViewModel.RefreshFeatureContextMenus();
            catalogViewModel.NotifyLiveSourceFoldersChanged();
            return;
        }

        if (catalogViewModel.GetInternetSource(folderId) is not { } folder)
        {
            return;
        }

        folder.Properties[InternetSourceRefreshSettings.EnabledKey] = wasLocked || !InternetSourceRefreshSettings.IsEnabled(folder);
        catalogViewModel.PersistCatalogDocument(folder);
        catalogViewModel.MarkCatalogEdited(isUndoRecorded: false);
        catalogViewModel.RefreshFeatureContextMenus();
    }
}

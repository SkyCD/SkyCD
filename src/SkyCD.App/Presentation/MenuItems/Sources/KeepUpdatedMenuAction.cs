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

internal sealed class KeepUpdatedMenuAction(ILocalizationService localizer, MainWindowViewModel window, string folderId, bool isChecked, KeepUpdatedMenuAction.SourceKind sourceKind)
    : BuiltInMenuItem("skycd.keep-updated", AppUiKeys.InternetSourceKeepUpdated, localizer)
{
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
        if (window.CatalogStorage is not { } repository || !window.IsCaptureCatalogOpen)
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
            window.MarkCatalogEdited(isUndoRecorded: false);
        });
        if (liveSourceChanged)
        {
            window.NotifyLiveSourceFoldersChanged();
        }

        window.RefreshFeatureContextMenus();
    }

    internal async Task ToggleInternetAsync()
    {
        var wasLocked = window.HasLockedCatalogProperties;
        if (wasLocked && (window.UnlockCatalogPropertiesAsync is null || !await window.UnlockCatalogPropertiesAsync()))
        {
            return;
        }

        if (window.GetLiveInternetSyncFolder(folderId) is { } liveFolder)
        {
            var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(liveFolder);
            var configuration = new Dictionary<string, object?>(CatalogItemProjection.ReadSourceConfigurationFields(liveFolder), StringComparer.Ordinal)
            {
                ["isEnabled"] = wasLocked || !enabled
            };
            liveFolder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
            window.PersistCatalogDocument(liveFolder);
            window.MarkCatalogEdited(isUndoRecorded: false);
            window.RefreshFeatureContextMenus();
            window.NotifyLiveSourceFoldersChanged();
            return;
        }

        if (window.GetInternetSource(folderId) is not { } folder)
        {
            return;
        }

        folder.Properties[InternetSourceRefreshSettings.EnabledKey] = wasLocked || !InternetSourceRefreshSettings.IsEnabled(folder);
        window.PersistCatalogDocument(folder);
        window.MarkCatalogEdited(isUndoRecorded: false);
        window.RefreshFeatureContextMenus();
    }
}

using Avalonia.Controls;
using SkyCD.Core.Catalog;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Properties;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public Func<Task<bool>>? UnlockCatalogPropertiesAsync { get; set; }
    public bool HasLockedCatalogProperties { get; set; }

    public CatalogDocument? GetInternetSource(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } document &&
        InternetSourceRefreshSettings.SupportsRefresh(document) ? document : null;

    public InternetSourceFile? GetInternetSourceFile(string id)
    {
        if (isDisposed || !IsCatalogInteractionEnabled || FindCatalogDocument(id) is not { } document)
        {
            return null;
        }

        if (InternetSourceFile.Resolve(document, FindCatalogDocument) is { } live)
        {
            return live with { CatalogGeneration = openCatalogState?.Generation };
        }

        return null;
    }

    public bool CanAddToCatalogParent(string? id)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (id is not null && visited.Add(id) && FindCatalogDocument(id) is { } document)
        {
            if (InternetSourceRefreshSettings.SupportsRefresh(document) ||
                InternetSourceRefreshSettings.IsLiveSyncFolder(document) ||
                document.Properties.ContainsKey(InternetSourceRefreshSettings.OwnerKey))
            {
                return false;
            }

            id = document.ParentId;
        }

        return true;
    }

    [RelayCommand]
    private async Task ToggleInternetSourceRefresh(string id)
    {
        var wasLocked = HasLockedCatalogProperties;
        if (wasLocked && (UnlockCatalogPropertiesAsync is null || !await UnlockCatalogPropertiesAsync()))
        {
            return;
        }

        if (GetLiveInternetSyncFolder(id) is { } liveFolder)
        {
            var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(liveFolder);
            var configuration = new Dictionary<string, object?>(CatalogRecordProjection.ReadSourceConfiguration(liveFolder), StringComparer.Ordinal)
            {
                [InternetSourceRefreshSettings.LiveAutomaticSyncKey] = (wasLocked || !enabled).ToString()
            };
            liveFolder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = configuration;
            PersistCatalogDocument(liveFolder);
            MarkCatalogEdited(isUndoRecorded: false);
            RefreshFeatureContextMenus();
            openCatalogState?.NotifyLiveSourceFoldersChanged();
            return;
        }

        if (GetInternetSource(id) is not { } folder)
        {
            return;
        }

        folder.Properties[InternetSourceRefreshSettings.EnabledKey] = wasLocked || !InternetSourceRefreshSettings.IsEnabled(folder);
        PersistCatalogDocument(folder);
        MarkCatalogEdited(isUndoRecorded: false);
        RefreshFeatureContextMenus();
    }

    private CatalogDocument? GetLiveInternetSyncFolder(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } folder &&
        InternetSourceRefreshSettings.IsLiveSyncFolder(folder) ? folder : null;

    private IEnumerable<MainMenuItemViewModel> BuildInternetSourceMenu(string? id)
    {
        if (id is null)
        {
            yield break;
        }

        if (GetLiveInternetSyncFolder(id) is not { } folder)
        {
            yield break;
        }

        var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(folder);
        yield return Separator();
        yield return new MainMenuItemViewModel
        {
            Header = LocalizationService.Current.Get(AppUiKeys.InternetSourceKeepUpdated),
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = !HasLockedCatalogProperties && enabled,
            Command = ToggleInternetSourceRefreshCommand,
            CommandParameter = id
        };
    }
}

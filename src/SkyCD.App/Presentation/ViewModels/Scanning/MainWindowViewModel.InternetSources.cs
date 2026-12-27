using SkyCD.Presentation.MenuItems.Sources;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Catalog.Writing;
using Avalonia.Controls;
using SkyCD.Presentation.Catalog;

using SkyCD.SDK.Database.Catalog.Properties;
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
    private Task ToggleInternetSourceRefresh(string id) =>
        ResolveMenuAction<KeepUpdatedMenuAction>().ForSource(id, false, KeepUpdatedMenuAction.SourceKind.Internet).ToggleInternetAsync();

    internal CatalogDocument? GetLiveInternetSyncFolder(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } folder &&
        InternetSourceRefreshSettings.IsLiveSyncFolder(folder) ? folder : null;
}

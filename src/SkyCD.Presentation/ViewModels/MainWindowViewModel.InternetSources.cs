using System.Threading;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private IReadOnlyList<ICatalogFileSource> catalogFileSources = [];
    private IReadOnlySet<string>? catalogFileSecretNames;

    public Func<Task<bool>>? UnlockCatalogPropertiesAsync { get; set; }
    public bool HasLockedCatalogProperties { get; set; }

    public CatalogDocument? GetInternetSource(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } document &&
        InternetSourceRefreshSettings.SupportsRefresh(document) ? document : null;

    public async Task<InternetSourceFile?> GetInternetSourceFileAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isDisposed || !IsCatalogInteractionEnabled || FindCatalogDocument(id) is not { } document)
        {
            return null;
        }

        if (InternetSourceFile.Resolve(document, FindCatalogDocument) is { } live)
        {
            return live with { CatalogGeneration = openCatalogState?.Generation };
        }

        if (catalogFileSources.Count == 0 || document.Type != CatalogDocumentType.File ||
            document.ParentId is not { } parentId || FindCatalogDocument(parentId) is not { } parent)
        {
            return null;
        }

        var generation = openCatalogState?.Generation;
        var sources = catalogFileSources;
        var fileRecord = CatalogRecordProjection.Read(document, secretNames: catalogFileSecretNames);
        foreach (var provider in sources)
        {
            var canCopy = await provider.CanCopyFileAsync(fileRecord, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (isDisposed || !IsCatalogInteractionEnabled || generation != openCatalogState?.Generation ||
                !ReferenceEquals(sources, catalogFileSources))
            {
                return null;
            }

            if (canCopy)
            {
                return new InternetSourceFile(document.Name, document.Size, parent)
                {
                    CopyLegacyFileAsync = async (target, token) =>
                    {
                        await using var stream = await provider.OpenCatalogItemAsStreamAsync(fileRecord, token)
                            .ConfigureAwait(false) ?? throw new FileNotFoundException(null, fileRecord.Name);
                        await stream.CopyToAsync(target, token).ConfigureAwait(false);
                    }
                };
            }
        }

        return null;
    }

    public bool CanAddToCatalogParent(string? id)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (id is not null && visited.Add(id) && FindCatalogDocument(id) is { } document)
        {
            if (InternetSourceRefreshSettings.SupportsRefresh(document) ||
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
            var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(liveFolder.Properties);
            liveFolder.Properties[InternetSourceRefreshSettings.LiveAutomaticSyncKey] = (wasLocked || !enabled).ToString();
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

        var enabled = InternetSourceRefreshSettings.IsLiveSyncEnabled(folder.Properties);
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

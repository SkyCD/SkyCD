using SkyCD.Core.Catalog;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

        if (catalogFileSources.Count == 0 || document.Type != CatalogDocumentType.File ||
            document.ParentId is not { } parentId || FindCatalogDocument(parentId) is not { } parent ||
            !InternetSourceRefreshSettings.IsAccount(parent))
        {
            return null;
        }

        var generation = openCatalogState?.Generation;
        var sources = catalogFileSources;
        var fileRecord = CatalogRecordProjection.Read(document, secretNames: catalogFileSecretNames);
        if (fileRecord.Properties.ContainsKey(KnownPropertyKeys.MimeType))
        {
            // The MIME property in an open request is a validation constraint. User downloads have no such constraint.
            var properties = new Dictionary<string, object?>(fileRecord.Properties, StringComparer.Ordinal);
            properties.Remove(KnownPropertyKeys.MimeType);
            fileRecord = fileRecord with { Properties = new ReadOnlyDictionary<string, object?>(properties) };
        }

        return new InternetSourceFile(document.Name, document.Size, parent)
        {
            CopyLegacyFileAsync = async (target, token) =>
            {
                foreach (var provider in sources)
                {
                    RequireCurrentCatalog();
                    token.ThrowIfCancellationRequested();
                    Stream stream;
                    try
                    {
                        stream = await provider.OpenCatalogItemAsStreamAsync(fileRecord, token).ConfigureAwait(false);
                    }
                    catch (CatalogFileSourceNotSupportedException)
                    {
                        continue;
                    }

                    await using (stream.ConfigureAwait(false))
                    {
                        RequireCurrentCatalog();
                        await stream.CopyToAsync(target, token).ConfigureAwait(false);
                    }
                    return;
                }

                throw new FileNotFoundException(null, fileRecord.Name);
            }
        };

        void RequireCurrentCatalog()
        {
            if (isDisposed || generation != openCatalogState?.Generation || !ReferenceEquals(sources, catalogFileSources))
            {
                throw new InvalidCatalogMediaTokenException();
            }
        }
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

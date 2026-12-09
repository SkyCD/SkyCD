using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event Action<string>? InternetSourceRefreshRequested;
    public Func<Task<bool>>? UnlockCatalogPropertiesAsync { get; set; }
    public bool HasLockedCatalogProperties { get; set; }

    public CatalogDocument? GetInternetSource(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } document &&
        InternetSourceRefreshSettings.SupportsRefresh(document) ? document : null;

    public InternetSourceFile? GetInternetSourceFile(string id)
    {
        if (isDisposed || IsCatalogLoading || FindCatalogDocument(id) is not { } document)
        {
            return null;
        }

        var file = InternetSourceFile.Resolve(document, FindCatalogDocument);
        return file?.LiveDocumentId is not null ? file with { CatalogGeneration = openCatalogState?.Generation } : file;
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

    public void DisconnectInternetSourceAccount(string id)
    {
        if (GetInternetSource(id) is not { } folder || !InternetSourceRefreshSettings.IsAccountConnection(folder))
        {
            return;
        }

        foreach (var key in folder.Properties.Keys.Where(InternetSourceRefreshSettings.IsEncryptedConnectionKey).ToArray())
        {
            folder.Properties.Remove(key);
        }

        if (!InternetSourceRefreshSettings.UsesPluginCredentials(folder))
        {
            folder.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey] = string.Empty;
        }
        folder.Properties[CatalogAccountReader.ConnectedKey] = false;
        PersistCatalogDocument(folder);
        MarkCatalogEdited(isUndoRecorded: false);
        RefreshFeatureContextMenus();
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

    private bool isInternetSourceNetworkOnline = true;

    public void SetInternetSourceNetworkOnline(bool isOnline)
    {
        if (isInternetSourceNetworkOnline == isOnline)
        {
            return;
        }

        isInternetSourceNetworkOnline = isOnline;
        RefreshInternetSourceCommand.NotifyCanExecuteChanged();
    }

    private bool CanRefreshInternetSource(string? id) =>
        isInternetSourceNetworkOnline || id is null || GetInternetSource(id) is not { } folder ||
        !Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix");

    [RelayCommand(CanExecute = nameof(CanRefreshInternetSource))]
    private void RefreshInternetSource(string id) => InternetSourceRefreshRequested?.Invoke(id);

    private CatalogDocument? GetLiveInternetSyncFolder(string id) =>
        !isDisposed && !IsCatalogLoading && FindCatalogDocument(id) is { } folder &&
        InternetSourceRefreshSettings.IsLiveSyncFolder(folder) ? folder : null;

    private IEnumerable<MainMenuItemViewModel> BuildInternetSourceMenu(string? id)
    {
        if (id is null)
        {
            yield break;
        }

        var liveFolder = GetLiveInternetSyncFolder(id);
        var folder = liveFolder ?? GetInternetSource(id);
        if (folder is null)
        {
            yield break;
        }

        var enabled = liveFolder is not null
            ? InternetSourceRefreshSettings.IsLiveSyncEnabled(folder.Properties)
            : InternetSourceRefreshSettings.IsEnabled(folder);
        yield return Separator();
        yield return new MainMenuItemViewModel
        {
            Header = LocalizationService.Current.Get(UiKeys.InternetSourceKeepUpdated),
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = !HasLockedCatalogProperties && enabled,
            Command = ToggleInternetSourceRefreshCommand,
            CommandParameter = id
        };
        if (liveFolder is null)
        {
            yield return new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(UiKeys.InternetSourceSyncNow),
                Command = RefreshInternetSourceCommand,
                CommandParameter = id
            };
        }
    }

    public void CompleteInternetSourceRefresh(
        CatalogDocument source, DateTimeOffset attemptedAt, IReadOnlyList<CatalogDocument>? documents, string? error)
    {
        if (GetInternetSource(source.Id) is not { } folder ||
            !Equals(folder.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey),
                source.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey)) ||
            !Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey),
                source.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey)) ||
            !Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey),
                source.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey)) ||
            !Equals(InternetSourceRefreshSettings.ReadEncryptedConnection(folder.Properties),
                InternetSourceRefreshSettings.ReadEncryptedConnection(source.Properties)) ||
            InternetSourceRefreshSettings.UsesPluginCredentials(folder) &&
                !Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.ConnectedKey),
                    source.Properties.GetValueOrDefault(CatalogAccountReader.ConnectedKey)))
        {
            return;
        }

        var repository = catalogRepository;
        void Apply()
        {
            if (documents is { Count: > 0 })
            {
                folder = ReplaceInternetSourceContents(folder, documents);
            }

            folder.Properties[InternetSourceRefreshSettings.LastAttemptKey] = attemptedAt.ToString("O", CultureInfo.InvariantCulture);
            if (error is null)
            {
                folder.Properties.Remove(InternetSourceRefreshSettings.ErrorKey);
            }
            else
            {
                folder.Properties[InternetSourceRefreshSettings.ErrorKey] = error;
            }

            PersistCatalogDocument(folder);
        }

        if (repository is null)
        {
            Apply();
        }
        else
        {
            DatabaseGate.InBatch(repository.Collection.Database, Apply);
        }

        MarkCatalogEdited(isUndoRecorded: false);
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
    }

    private CatalogDocument ReplaceInternetSourceContents(CatalogDocument root, IReadOnlyList<CatalogDocument> incoming)
    {
        var entries = GetAllCatalogEntries();
        var existingIds = entries.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var byParent = entries.Where(item => item.ParentId is not null)
            .ToLookup(item => item.ParentId!, StringComparer.Ordinal);
        var account = InternetSourceRefreshSettings.IsAccount(root);
        root.Properties.TryGetValue(InternetSourceRefreshSettings.OwnerKey, out var rootOwner);
        var incomingRoot = incoming[0];
        var incomingByParent = incoming.Skip(1).Where(item => item.ParentId is not null)
            .ToLookup(item => item.ParentId!, StringComparer.Ordinal);

        const string recordKey = "AccountRecordId";
        bool IsOwned(CatalogDocument item) => account
            ? item.Properties.ContainsKey(recordKey) &&
              Equals(item.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), root.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey)) &&
              Equals(item.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey), root.Properties.GetValueOrDefault(CatalogAccountReader.KeyKey))
            : rootOwner is not null && item.Properties.TryGetValue(InternetSourceRefreshSettings.OwnerKey, out var owner) &&
              Equals(owner, rootOwner);
        string SourceKey(CatalogDocument item) => item.Properties.GetValueOrDefault(
            account ? recordKey : InternetSourceRefreshSettings.EntryNameKey) as string ?? item.Name;

        bool RemoveIfOwned(CatalogDocument item)
        {
            if (!IsOwned(item))
            {
                return false;
            }

            var allChildrenRemoved = true;
            foreach (var child in byParent[item.Id])
            {
                allChildrenRemoved &= RemoveIfOwned(child);
            }

            if (allChildrenRemoved)
            {
                if (catalogRepository is { } repository)
                {
                    using var stored = repository.Collection.GetDocument(item.Id);
                    if (stored is not null)
                    {
                        repository.Collection.Delete(stored);
                    }
                }

                inMemoryCatalogEntries?.RemoveAll(entry => entry.Id == item.Id);
            }

            return allChildrenRemoved;
        }

        void UpdateChildren(string incomingParent, string currentParent)
        {
            var existing = byParent[currentParent].Where(IsOwned).ToLookup(SourceKey, StringComparer.Ordinal);
            var retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in incomingByParent[incomingParent])
            {
                var path = item.Properties.GetValueOrDefault(InternetSourceRefreshSettings.FilePathKey);
                var match = existing[SourceKey(item)].OrderByDescending(candidate => candidate.Id == item.Id)
                    .ThenByDescending(candidate => path is not null &&
                        Equals(candidate.Properties.GetValueOrDefault(InternetSourceRefreshSettings.FilePathKey), path))
                    .FirstOrDefault(candidate => candidate.Type == item.Type && !retained.Contains(candidate.Id));
                var childId = match?.Id ?? (existingIds.Add(item.Id) ? item.Id : Guid.NewGuid().ToString("N"));
                retained.Add(childId);
                PersistCatalogDocument(CopyInternetSourceDocument(item, match, childId, currentParent));
                UpdateChildren(item.Id, childId);
            }

            foreach (var old in existing.SelectMany(group => group).Where(item => !retained.Contains(item.Id)))
            {
                RemoveIfOwned(old);
            }
        }

        UpdateChildren(incomingRoot.Id, root.Id);
        return CopyInternetSourceDocument(incomingRoot, root, root.Id, root.ParentId);
    }

    private static CatalogDocument CopyInternetSourceDocument(CatalogDocument incoming, CatalogDocument? previous,
        string id, string? parentId)
    {
        var properties = previous is null ? new PropertiesCollection() : new PropertiesCollection(previous.Properties);
        if (InternetSourceRefreshSettings.UsesPluginCredentials(incoming) ||
            incoming.Properties.Keys.Any(InternetSourceRefreshSettings.IsEncryptedConnectionKey))
        {
            foreach (var key in properties.Keys.Where(InternetSourceRefreshSettings.IsEncryptedConnectionKey).ToArray())
            {
                properties.Remove(key);
            }
        }

        foreach (var property in incoming.Properties)
        {
            properties[property.Key] = property.Value;
        }
        InternetSourceRefreshSettings.NormalizeEncryptedConnection(properties);

        var name = previous?.Name ?? incoming.Name;
        if (previous is not null && (Equals(incoming.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix") ||
            Equals(previous.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix")))
        {
            if (previous.Name == "MAGIX — MAGIX Service Center" ||
                string.Equals(previous.Name + ".exe", incoming.Name, StringComparison.Ordinal))
            {
                name = incoming.Name;
            }

            foreach (var key in new[] { "URL", "Serial number" })
            {
                if (!incoming.Properties.ContainsKey(key))
                {
                    properties.Remove(key);
                }
            }
        }

        return new CatalogDocument
        {
            Id = id,
            Name = name,
            ParentId = parentId,
            Type = incoming.Type,
            Size = incoming.Size,
            ChildrenCount = incoming.ChildrenCount,
            ContentsState = incoming.ContentsState,
            Status = previous?.Status ?? incoming.Status,
            Properties = properties
        };
    }
}

using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

/// <summary>Owns the catalog services and live source registrations exposed by the desktop host.</summary>
public sealed class CatalogServiceHost(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel,
    Action<Type, Exception> reportFailure,
    Func<IReadOnlySet<string>>? resolveSecretNames = null, AppBackgroundServiceHost? backgroundServiceHost = null,
    Func<Task<bool>>? ensurePassword = null,
    Func<string, int, CancellationToken, Task<IAsyncDisposable>>? scheduleInternetSource = null)
{
    private readonly AppBackgroundServiceHost backgroundServices = backgroundServiceHost ?? new([]);
    private readonly CatalogItemPropertyStore itemProperties = new(catalog, resolveViewModel, resolveSecretNames, ensurePassword);
    private readonly CatalogSnapshotReader snapshots = new(catalog, resolveSecretNames);
    private readonly CatalogRecordReplacement replacement = new(catalog);
    private readonly SemaphoreSlim synchronization = new(1, 1);
    private readonly Dictionary<string, ActiveSource> activeSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> liveSyncAttempts = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Generation, string FolderId), IAsyncDisposable> internetSourceTasks = [];
    private int liveSyncGeneration;

    public ICatalogService ForPlugin(string pluginId) => new PluginCatalogService(this, pluginId);

    internal async Task CreateSourceFolderAsync(ILiveSource selectedSource, int generation, string? parentId,
        string name, string folderType,
        IReadOnlyDictionary<string, string?> settings, string? physicalRoot,
        IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources, CancellationToken cancellationToken)
    {
        var matches = sources.Where(source => source.Source.SupportedFolderTypes.Contains(folderType, StringComparer.Ordinal))
            .ToArray();
        if (matches.Length > 1)
        {
            throw new LiveSourceTypeConflictException(folderType);
        }

        if (matches is not [var match] || !ReferenceEquals(match.Source, selectedSource))
        {
            throw new SourceRecordImportException();
        }

        var secretProperties = new HashSet<string>((selectedSource as IHasSecretProperties)?.SecretPropertiesNames ?? [],
            StringComparer.OrdinalIgnoreCase);
        await resolveViewModel().CreateLiveSourceFolderAsync(generation, parentId, name, folderType, settings, secretProperties,
            physicalRoot, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
    }

    internal async Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> records,
        IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources, CancellationToken cancellationToken)
    {
        await replacement.ReplaceAsync(records, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
        catalog.NotifyDocumentsReplaced(reportFailure);
    }

    public Task SynchronizeAsync(IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources) =>
        SynchronizeAsync(sources, null, CancellationToken.None);

    internal Task RefreshDueSourcesAsync(IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources,
        DateTimeOffset now, CancellationToken cancellationToken) =>
        SynchronizeAsync(sources, now, cancellationToken);

    internal Task RefreshDueSourceAsync(IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources,
        string folderId, int generation, DateTimeOffset now, CancellationToken cancellationToken) =>
        SynchronizeAsync(sources, now, cancellationToken, (generation, folderId));

    internal async Task RefreshViewedSourceAsync(string folderId, IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        (ActiveSource Source, CatalogRecord Folder)? target;
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var repository = catalog.Repository;
            target = repository is null ? null : DatabaseGate.Run<(ActiveSource, CatalogRecord)?>(repository.Collection.Database, () =>
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                string? currentId = folderId;
                while (currentId is not null && visited.Add(currentId) &&
                       repository.Get(currentId) is { } folder)
                {
                    if (folder.Properties.GetValueOrDefault(CatalogRecordProjection.SourceTypeProperty) is string sourceType)
                    {
                        return activeSources.TryGetValue(currentId, out var active) && active.Token.IsCurrent &&
                               string.Equals(active.Token.SourceType, sourceType, StringComparison.Ordinal)
                            ? (active, CatalogRecordProjection.Read(folder, readSourceConfiguration: true))
                            : null;
                    }

                    currentId = folder.ParentId;
                }

                return null;
            });
        }
        finally
        {
            synchronization.Release();
        }

        if (target is { } refresh && refresh.Source.Token.IsCurrent)
        {
            var liveSource = refresh.Source.Source;
            await CatalogPropertyProtection.RunForPluginPropertiesAsync(liveSource as IHasSecretProperties, async () =>
            {
                await liveSource.RefreshAsync(refresh.Folder, refresh.Source.Token, progress, cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
    }

    internal async Task CopyLiveSourceFileAsync(InternetSourceFile file, Stream destination, CancellationToken cancellationToken)
    {
        LiveCatalogRegistration token;
        IRemoteCatalogFileSession session;
        string path;
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (file.CatalogGeneration != catalog.Generation || file.LiveDocumentId is not { } id ||
                !activeSources.TryGetValue(file.Source.Id, out var source) ||
                !source.Token.IsCurrent || source.Source.Type != LiveSourceType.InternetSource ||
                source.Source is not IRemoteCatalogFileSession files)
            {
                throw new InvalidCatalogMediaTokenException();
            }

            token = source.Token;
            session = files;
            path = DatabaseGate.Run(token.Repository.Collection.Database, () =>
            {
                var document = token.Repository.Get(id) ?? throw new InvalidCatalogMediaTokenException();
                return MainWindowViewModel.RequireLiveTransferPath(document, token);
            });
        }
        finally
        {
            synchronization.Release();
        }

        if (!token.IsCurrent)
        {
            throw new InvalidCatalogMediaTokenException();
        }

        await session.CopyFileToAsync(path, destination, cancellationToken).ConfigureAwait(false);
        if (!token.IsCurrent)
        {
            throw new InvalidCatalogMediaTokenException();
        }
    }

    private async Task SynchronizeAsync(IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources,
        DateTimeOffset? scheduledAt, CancellationToken cancellationToken,
        (int Generation, string FolderId)? scheduledSource = null)
    {
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var repository = catalog.Repository;
            var generation = catalog.Generation;
            if (scheduledSource is { } target && target.Generation != generation)
            {
                return;
            }

            if (liveSyncGeneration != generation)
            {
                liveSyncAttempts.Clear();
                liveSyncGeneration = generation;
            }

            var interval = TimeSpan.FromMinutes(InternetSourceRefreshSettings.DefaultIntervalMinutes);
            if (scheduledAt is { } time)
            {
                var isDue = scheduledSource is { } folder
                    ? liveSyncAttempts.TryGetValue(folder.FolderId, out var last) && time - last >= interval
                    : liveSyncAttempts.Values.Any(attempt => time - attempt >= interval);
                if (!isDue)
                {
                    return;
                }
            }

            var candidates = sources.SelectMany(source => source.Source.SupportedFolderTypes
                    .Distinct(StringComparer.Ordinal)
                    .Select(type => (Type: type, source.PluginId, source.Source)))
                .ToLookup(source => source.Type, StringComparer.Ordinal);
            if (candidates.Count == 0 && activeSources.Count == 0 && internetSourceTasks.Count == 0)
            {
                return;
            }

            var expected = new Dictionary<string, (CatalogRecord Folder, string PluginId, ILiveSource Source)>(
                StringComparer.Ordinal);

            if (repository is not null && resolveViewModel().CanWriteLiveSources(repository))
            {
                var folders = DatabaseGate.Run(repository.Collection.Database, () =>
                    repository.GetAll()
                        .Where(entry => entry.Type == CatalogDocumentType.Folder &&
                                        !MainWindowViewModel.IsPausedCaptureFolder(entry) &&
                                        entry.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty))
                        .ToArray());
                foreach (var folder in folders)
                {
                    if (folder.Properties.GetValueOrDefault(CatalogRecordProjection.SourceTypeProperty) is not string type)
                    {
                        continue;
                    }

                    var matches = candidates[type].ToArray();
                    if (matches is [var match])
                    {
                        try
                        {
                            expected.Add(folder.Id,
                                (CatalogRecordProjection.Read(folder, readSourceConfiguration: true), match.PluginId, match.Source));
                        }
                        catch (SourceRecordImportException exception)
                        {
                            reportFailure(match.Source.GetType(), exception);
                        }
                    }
                    else if (matches.Length > 1)
                    {
                        reportFailure(typeof(CatalogServiceHost), new LiveSourceTypeConflictException(type));
                    }
                }
            }

            var automatic = expected.Where(entry => entry.Value.Source.Type == LiveSourceType.InternetSource &&
                InternetSourceRefreshSettings.IsLiveSyncEnabled(entry.Value.Folder.Properties)).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var id in liveSyncAttempts.Keys.Where(id => !automatic.Contains(id)).ToArray())
            {
                liveSyncAttempts.Remove(id);
            }

            if (scheduledAt is null)
            {
                foreach (var id in automatic.Where(activeSources.ContainsKey))
                {
                    liveSyncAttempts.TryAdd(id, DateTimeOffset.UtcNow - interval);
                }
            }

            var due = scheduledAt is { } now
                ? automatic.Where(id => (scheduledSource is null || scheduledSource.Value.FolderId == id) &&
                                        liveSyncAttempts.TryGetValue(id, out var last) && now - last >= interval)
                    .ToHashSet(StringComparer.Ordinal)
                : [];
            var stale = activeSources
                .Where(entry => !entry.Value.Token.IsCurrent ||
                                !expected.TryGetValue(entry.Key, out var next) ||
                                !ReferenceEquals(next.Source, entry.Value.Source) ||
                                !Equals(next.Folder.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceRoot),
                                    entry.Value.Token.PhysicalRoot) || due.Contains(entry.Key))
                .ToArray();
            foreach (var (id, source) in stale)
            {
                source.Token.Revoke();
                activeSources.Remove(id);
            }

            foreach (var (_, source) in stale)
            {
                try
                {
                    await backgroundServices.DetachAsync(source).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    reportFailure(source.Source.GetType(), exception);
                }
            }

            if (scheduledAt is null)
            {
                await SynchronizeInternetSourceTasksAsync(automatic, generation, cancellationToken).ConfigureAwait(false);
            }

            if (repository is null)
            {
                return;
            }

            foreach (var (id, (folder, pluginId, source)) in expected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (activeSources.ContainsKey(id) || catalog.Generation != generation ||
                    scheduledAt.HasValue && !due.Contains(id))
                {
                    continue;
                }

                var protectedSource = source as IHasSecretProperties;
                var token = new LiveCatalogRegistration(pluginId, id, folder.SourceType!, repository, generation,
                    catalog, protectedSource?.SecretPropertiesNames ?? [],
                    folder.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceRoot) as string);
                if (automatic.Contains(id))
                {
                    liveSyncAttempts[id] = scheduledAt ?? DateTimeOffset.UtcNow;
                }

                try
                {
                    var worker = new ActiveSource(source, token, folder);
                    if (await backgroundServices.AttachAsync(worker, cancellationToken).ConfigureAwait(false))
                    {
                        activeSources.Add(id, worker);
                    }
                    else
                    {
                        token.Revoke();
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    token.Revoke();
                    throw;
                }
                catch (Exception exception)
                {
                    token.Revoke();
                    reportFailure(source.GetType(), exception);
                }
            }
        }
        finally
        {
            synchronization.Release();
        }
    }

    private async Task SynchronizeInternetSourceTasksAsync(IReadOnlySet<string> automatic, int generation,
        CancellationToken cancellationToken)
    {
        if (scheduleInternetSource is null)
        {
            return;
        }

        foreach (var (key, registration) in internetSourceTasks.ToArray())
        {
            if (key.Generation != generation || !automatic.Contains(key.FolderId))
            {
                await registration.DisposeAsync().ConfigureAwait(false);
                internetSourceTasks.Remove(key);
            }
        }

        foreach (var folderId in automatic)
        {
            var key = (generation, folderId);
            if (!internetSourceTasks.ContainsKey(key))
            {
                var registration = await scheduleInternetSource(folderId, generation, cancellationToken).ConfigureAwait(false);
                internetSourceTasks.Add(key, registration);
            }
        }
    }

    private sealed class ActiveSource(ILiveSource source, LiveCatalogRegistration token, CatalogRecord folder)
        : IAppBackgroundService
    {
        public ILiveSource Source => source;
        public LiveCatalogRegistration Token => token;

        public Task StartAsync(CancellationToken cancellationToken) =>
            CatalogPropertyProtection.RunForPluginPropertiesAsync(source as IHasSecretProperties, async () =>
            {
                await source.RegisterAsync(folder, token, cancellationToken).ConfigureAwait(false);
                return true;
            });

        public Task StopAsync(CancellationToken cancellationToken)
        {
            token.Revoke();
            return source.UnregisterAsync(token, cancellationToken);
        }
    }

    private sealed class PluginCatalogService(CatalogServiceHost host, string pluginId) : ICatalogService
    {
        public string? OpenedCatalogPath => host.OpenedCatalogPath;

        public Task<bool> SelectItemAsync(string id, CancellationToken cancellationToken = default)
        {
            var generation = host.CatalogGeneration;
            return Dispatcher.UIThread.InvokeAsync(
                () => host.HasCatalog && host.CatalogGeneration == generation &&
                    host.ResolveViewModel().SelectCatalogItem(id),
                DispatcherPriority.Normal, cancellationToken).GetTask();
        }

        public IQueryable<CatalogRecord> QueryDocuments() => new CatalogDocumentQuery<CatalogRecord>(
            new CatalogQueryProvider(host.snapshots, host.itemProperties.BindQueryUpdate()), null);

        public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
            CancellationToken cancellationToken = default) =>
            Task.FromException(new UnauthorizedAccessException("Replacing the catalog is reserved for the host."));

        public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
            CancellationToken cancellationToken = default) =>
            host.ResolveViewModel().UpsertLiveSourceRecordAsync(Validate(token), record, cancellationToken);

        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
            CancellationToken cancellationToken = default) =>
            host.ResolveViewModel().DeleteLiveSourceRecordAsync(Validate(token), sourceRecordId, cancellationToken);

        private LiveCatalogRegistration Validate(ICatalogMediaToken token) =>
            token is LiveCatalogRegistration registration && registration.IsCurrent &&
            string.Equals(registration.PluginId, pluginId, StringComparison.Ordinal)
                ? registration
                : throw new InvalidCatalogMediaTokenException();
    }

    private int CatalogGeneration => catalog.Generation;

    private bool HasCatalog => catalog.Repository is not null;

    private string? OpenedCatalogPath => catalog.Path;

    private MainWindowViewModel ResolveViewModel() => resolveViewModel();
}

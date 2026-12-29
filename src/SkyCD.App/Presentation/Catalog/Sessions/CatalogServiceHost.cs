using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Catalog.Exceptions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.Json;
using SkyCD.SDK.Database.Catalog.Properties;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog.Properties.Security;

using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.Sources.Live.Configuration;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Collections;


namespace SkyCD.Presentation.Catalog;

/// <summary>Owns the catalog services and live source registrations exposed by the desktop host.</summary>
public sealed class CatalogServiceHost(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel,
    Action<Type, Exception> reportFailure,
    Func<IReadOnlySet<string>>? resolveSecretNames = null, AppBackgroundServiceHost? backgroundServiceHost = null,
    Func<Task<bool>>? ensurePassword = null, DatabaseManager? catalogDatabases = null) : IDisposable
{
    private readonly AppBackgroundServiceHost backgroundServices = backgroundServiceHost ?? new([]);
    private readonly CatalogItemPropertyStore itemProperties = new(catalog, resolveViewModel, resolveSecretNames, ensurePassword);
    private readonly IndependentCatalogRegistry independentCatalogs = new(catalogDatabases, resolveSecretNames);
    private readonly SemaphoreSlim synchronization = new(1, 1);
    private readonly ConcurrentDictionary<string, IReadOnlySet<string>> sourceSecrets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActiveSource> activeSources = new(StringComparer.Ordinal);

    public ICatalogCollection ForPlugin(string pluginId) => new PluginCatalogCollection(this, pluginId);

    private Func<IReadOnlySet<string>>? ResolveSecretNames => resolveSecretNames;

    public void Dispose() => independentCatalogs.Dispose();

    internal async Task CreateSourceFolderAsync(ILiveSourceCapability selectedSource, int generation, string? parentId,
        string name, string folderType,
        IReadOnlyDictionary<string, string?> settings, string? physicalRoot,
        IReadOnlyCollection<(string PluginId, ILiveSourceCapability Source)> sources, CancellationToken cancellationToken)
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
        await resolveViewModel().CreateLiveSourceFolderAsync(generation, parentId, name, folderType, selectedSource.ConfigurationModelType, settings, secretProperties,
            physicalRoot, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
    }

    internal async Task CreateSourceFolderAsync(ILiveSourceCapability selectedSource, int generation, string? parentId,
        string name, string folderType,
        ILiveSourceConfigurationModel settings, string? physicalRoot,
        IReadOnlyCollection<(string PluginId, ILiveSourceCapability Source)> sources, CancellationToken cancellationToken)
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
        await resolveViewModel().CreateLiveSourceFolderAsync(generation, parentId, name, folderType, selectedSource.ConfigurationModelType, settings, secretProperties,
            physicalRoot, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
    }

    internal async Task ReplaceAsync(IAsyncEnumerable<CatalogItem> records,
        IReadOnlyCollection<(string PluginId, ILiveSourceCapability Source)> sources, CancellationToken cancellationToken)
    {
        await new CatalogItemReplacement(catalog, secretNames: resolveSecretNames?.Invoke()).ReplaceAsync(records, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
        catalog.NotifyDocumentsReplaced(reportFailure);
    }

    internal async Task RefreshViewedSourceAsync(string folderId, IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        (ActiveSource Source, CatalogItem Folder)? target;
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var repository = catalog.Repository;
            target = repository is null ? null : DatabaseGate.Run<(ActiveSource, CatalogItem)?>(repository.Collection.Database, () =>
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                string? currentId = folderId;
                while (currentId is not null && visited.Add(currentId) &&
                       repository.Get(currentId) is { } folder)
                {
                    if (folder.Properties.GetValueOrDefault(CatalogItemProjection.SourceTypeProperty) is string sourceType)
                    {
                        return activeSources.TryGetValue(currentId, out var active) && active.Registration.IsCurrent &&
                               string.Equals(active.Registration.SourceType, sourceType, StringComparison.Ordinal)
                            ? (active, CatalogItemProjection.ReadLiveSourceFolder(folder, active.Source.ConfigurationModelType))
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

        if (target is { } refresh && refresh.Source.Registration.IsCurrent)
        {
            var liveSource = refresh.Source.Source;
            await CatalogPropertyProtection.RunForPluginPropertiesAsync(liveSource as IHasSecretProperties, async () =>
            {
                await liveSource.RefreshAsync(refresh.Folder, progress, cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
    }

    internal async Task<bool> LiveSourceFileExistsAsync(InternetSourceFile file, CancellationToken cancellationToken)
    {
        var (registration, source, item) = await ResolveLiveSourceFileAsync(file, cancellationToken).ConfigureAwait(false);
        var exists = await source.ExistsAsync(item, cancellationToken).ConfigureAwait(false);
        if (!registration.IsCurrent) throw new InvalidLiveSourceRegistrationException();
        return exists;
    }

    internal async Task CopyLiveSourceFileAsync(InternetSourceFile file, Stream destination, CancellationToken cancellationToken)
    {
        var (registration, source, item) = await ResolveLiveSourceFileAsync(file, cancellationToken).ConfigureAwait(false);
        await source.DownloadAsync(item, destination, cancellationToken).ConfigureAwait(false);
        if (!registration.IsCurrent) throw new InvalidLiveSourceRegistrationException();
    }

    private async Task<(LiveCatalogRegistration Registration, IInternetSourceCapability Source, CatalogItem Item)>
        ResolveLiveSourceFileAsync(InternetSourceFile file, CancellationToken cancellationToken)
    {
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (file.CatalogGeneration != catalog.Generation || file.LiveDocumentId is not { } id ||
                !activeSources.TryGetValue(file.Source.Id, out var source) ||
                !source.Registration.IsCurrent || source.Source is not IInternetSourceCapability internetSource)
                throw new InvalidLiveSourceRegistrationException();

            var registration = source.Registration;
            var item = DatabaseGate.Run(registration.Repository.Collection.Database, () =>
            {
                var document = registration.Repository.Get(id) ?? throw new InvalidLiveSourceRegistrationException();
                MainWindowViewModel.ValidateLiveTransferRecord(document, registration);
                var segments = new Stack<string>();
                segments.Push(document.Name);
                var parentId = document.ParentId;
                while (parentId != registration.FolderId && parentId is not null)
                {
                    var parent = registration.Repository.Get(parentId) ?? throw new InvalidLiveSourceRegistrationException();
                    segments.Push(parent.Name);
                    parentId = parent.ParentId;
                }
                return CatalogItemProjection.Read(document) with { Path = string.Join('/', segments) };
            });
            if (!registration.IsCurrent) throw new InvalidLiveSourceRegistrationException();
            return (registration, internetSource, item);
        }
        finally
        {
            synchronization.Release();
        }
    }

    public async Task SynchronizeAsync(IReadOnlyCollection<(string PluginId, ILiveSourceCapability Source)> sources,
        CancellationToken cancellationToken = default)
    {
        await synchronization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var repository = catalog.Repository;
            var generation = catalog.Generation;
            var candidates = sources.SelectMany(source => source.Source.SupportedFolderTypes
                    .Distinct(StringComparer.Ordinal)
                    .Select(type => (Type: type, source.PluginId, source.Source)))
                .ToLookup(source => source.Type, StringComparer.Ordinal);
            if (candidates.Count == 0 && activeSources.Count == 0)
            {
                return;
            }

            var expected = new Dictionary<string, (CatalogItem Folder, string PluginId, ILiveSourceCapability Source)>(
                StringComparer.Ordinal);

            if (repository is not null && resolveViewModel().CanWriteLiveSources(repository))
            {
                var folders = DatabaseGate.Run(repository.Collection.Database, () =>
                    repository.GetAll()
                        .Where(entry => entry.Type == CatalogDocumentType.Folder &&
                                        entry.Properties.ContainsKey(CatalogItemProjection.SourceTypeProperty))
                        .ToArray());
                foreach (var folder in folders)
                {
                    if (folder.Properties.GetValueOrDefault(CatalogItemProjection.SourceTypeProperty) is not string type)
                    {
                        continue;
                    }

                    var matches = candidates[type].ToArray();
                    if (matches is [var match])
                    {
                        if (match.Source is IFactorySourceCapability && !MainWindowViewModel.IsLiveSourceEnabled(folder))
                        {
                            continue;
                        }

                        try
                        {
                            var record = CatalogItemProjection.ReadLiveSourceFolder(folder, match.Source.ConfigurationModelType);
                            if (match.Source is IInternetSourceCapability || IsEnabled(record))
                            {
                                expected.Add(folder.Id, (record, match.PluginId, match.Source));
                            }
                        }
                        catch (Exception exception) when (exception is SourceRecordImportException or JsonException or ArgumentException or NotSupportedException)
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

            var stale = activeSources
                .Where(entry => !entry.Value.Registration.IsCurrent ||
                                !expected.TryGetValue(entry.Key, out var next) ||
                                !ReferenceEquals(next.Source, entry.Value.Source) ||
                                !Equals(next.Folder.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceRoot),
                                    entry.Value.Registration.PhysicalRoot) ||
                                entry.Value.Source is IInternetSourceCapability &&
                                IsEnabled(next.Folder) != entry.Value.AutomaticRefresh)
                .ToArray();
            foreach (var (id, source) in stale)
            {
                source.Registration.Revoke();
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

            if (repository is null)
            {
                return;
            }

            foreach (var (id, (folder, pluginId, source)) in expected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (activeSources.ContainsKey(id) || catalog.Generation != generation)
                {
                    continue;
                }

                var protectedSource = source as IHasSecretProperties;
                sourceSecrets[pluginId] = new HashSet<string>(protectedSource?.SecretPropertiesNames ?? [], StringComparer.OrdinalIgnoreCase);
                var registration = new LiveCatalogRegistration(pluginId, id, folder.SourceType!, repository, generation,
                    catalog, protectedSource?.SecretPropertiesNames ?? [],
                    folder.Properties.GetValueOrDefault(MainWindowViewModel.LiveSourceRoot) as string);
                try
                {
                    var worker = new ActiveSource(source, registration, folder, backgroundServices);
                    if (await backgroundServices.AttachAsync(worker, cancellationToken).ConfigureAwait(false))
                    {
                        activeSources.Add(id, worker);
                    }
                    else
                    {
                        registration.Revoke();
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    registration.Revoke();
                    throw;
                }
                catch (Exception exception)
                {
                    registration.Revoke();
                    reportFailure(source.GetType(), exception);
                }
            }
        }
        finally
        {
            synchronization.Release();
        }
    }

    private static bool IsEnabled(CatalogItem folder) =>
        folder.Properties.GetValue<ILiveSourceConfigurationModel>(KnownPropertyKeys.LiveSourceConfiguration)?.IsEnabled == true;

    private sealed class ActiveSource(ILiveSourceCapability source, LiveCatalogRegistration registration, CatalogItem folder,
        AppBackgroundServiceHost backgroundServices) : IAppBackgroundService
    {
        private readonly List<IAsyncDisposable> tasks = [];

        public ILiveSourceCapability Source => source;
        public LiveCatalogRegistration Registration => registration;
        public bool AutomaticRefresh => IsEnabled(folder);

        public Task StartAsync(CancellationToken cancellationToken) =>
            CatalogPropertyProtection.RunForPluginPropertiesAsync(source as IHasSecretProperties, async () =>
            {
                await source.RegisterAsync(folder, cancellationToken).ConfigureAwait(false);
                try
                {
                    foreach (var task in source.CreateBackgroundTasks(folder))
                    {
                        tasks.Add(await backgroundServices.AttachTaskAsync(task, cancellationToken).ConfigureAwait(false));
                    }
                }
                catch
                {
                    await StopAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }

                return true;
            });

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            registration.Revoke();
            while (tasks.Count > 0)
            {
                await tasks[^1].DisposeAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
                tasks.RemoveAt(tasks.Count - 1);
            }

            await source.UnregisterAsync(registration.FolderId, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class PluginCatalogCollection(CatalogServiceHost host, string pluginId)
        : ICatalogCollection, IAsyncEnumerable<ICatalog>
    {
        public ICatalog Active => host.GetDisplayedCatalog(pluginId);
        private EventHandler<ICatalog>? changed;
        private ICatalog? previousCatalog;
        public event EventHandler<ICatalog>? Changed
        {
            add
            {
                if (changed is null)
                {
                    previousCatalog = Active;
                    host.GetApplicationState().Changed += OnDisplayedChanged;
                    host.independentCatalogs.Changed += OnIndependentChanged;
                }
                changed += value;
            }
            remove
            {
                changed -= value;
                if (changed is null)
                {
                    host.GetApplicationState().Changed -= OnDisplayedChanged;
                    host.independentCatalogs.Changed -= OnIndependentChanged;
                }
            }
        }

        private void OnDisplayedChanged(object? sender, OpenCatalogChange change)
        {
            var current = Active;
            if (previousCatalog?.Id == current.Id) return;
            if (previousCatalog is not null) Publish(previousCatalog);
            previousCatalog = current;
            Publish(current);
        }

        private void OnIndependentChanged(string owner, ICatalog catalog)
        {
            if (string.Equals(owner, pluginId, StringComparison.Ordinal)) Publish(catalog);
        }

        private void Publish(ICatalog item)
        {
            if (changed is not { } subscribers) return;
            foreach (EventHandler<ICatalog> subscriber in subscribers.GetInvocationList())
            {
                try { subscriber(this, item); }
                catch (Exception exception) { SkyCD.SDK.Plugins.PluginFailure.Publish(subscriber.Method.DeclaringType ?? typeof(PluginCatalogCollection), "catalog-change", exception); }
            }
        }

        public ICatalog? FindById(string id)
        {
            ArgumentNullException.ThrowIfNull(id);
            return string.Equals(id, host.GetApplicationCatalogId(), StringComparison.Ordinal)
                ? host.GetDisplayedCatalog(pluginId)
                : host.independentCatalogs.Get(pluginId, id);
        }

        public Task<ICatalog?> FindByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<ICatalog?>(FindById(id));
        }

        public ICatalog CreateTemporary() => host.independentCatalogs.CreateTemporary(pluginId);

        public Task<bool> SelectItemAsync(string id, CancellationToken cancellationToken = default)
        {
            var generation = host.CatalogGeneration;
            return Dispatcher.UIThread.InvokeAsync(
                () => host.HasCatalog && host.CatalogGeneration == generation &&
                    host.ResolveViewModel().SelectCatalogItem(id), DispatcherPriority.Normal, cancellationToken).GetTask();
        }

        private ICatalog[] Snapshot() =>
            [host.GetDisplayedCatalog(pluginId), .. host.independentCatalogs.GetOwned(pluginId)];

        private IQueryable<ICatalog> Queryable => Snapshot().AsQueryable();

        public Type ElementType => Queryable.ElementType;
        public System.Linq.Expressions.Expression Expression => Queryable.Expression;
        public IQueryProvider Provider => Queryable.Provider;
        public IEnumerator<ICatalog> GetEnumerator() => Queryable.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<ICatalog> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            Snapshot().ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken);
    }

    private sealed class DisplayedCatalogRepository(CatalogServiceHost host, string pluginId,
        OpenCatalogState.CatalogIdentity boundIdentity, string id) : IWorkingCatalogRepository, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
    {
        private bool disposed;
        private readonly CatalogTransactions transactions = new();

        public string Id => id;

        public string? FileName
        {
            get
            {
                VerifyAccess();
                return host.GetApplicationState().FileName;
            }
        }

        public string? FileFormatId
        {
            get
            {
                VerifyAccess();
                return host.GetApplicationState().FileFormatId;
            }
        }

        public bool HasUnsavedChanges
        {
            get
            {
                VerifyAccess();
                return host.GetApplicationState().HasUnsavedChanges;
            }
        }

        public ICatalogItemsCollection Items => this;
        private CatalogItemObserver? observer;
        public event EventHandler<CatalogItem>? Changed
        {
            add
            {
                VerifyAccess();
                var repository = host.GetApplicationState().Repository ?? throw new InvalidOperationException("The catalog is unavailable.");
                if (observer is null)
                {
                    observer = new CatalogItemObserver(repository.Collection, Queryable, this);
                    SubscribeToCatalogState();
                }
                observer.Changed += value;
            }
            remove { if (observer is not null) observer.Changed -= value; }
        }
        bool ICollection<CatalogItem>.IsReadOnly => false;
        public OpenCatalogState State => host.GetApplicationState();
        public RepositoryManager? Repositories => null;
        public bool IsTemporary => false;

        Task<TResult> IQueryableCollection<CatalogItem, string>.InTransactionAsync<TResult>(
            Func<CancellationToken, Task<TResult>> operation, Func<Task>? onRollback, CancellationToken cancellationToken)
        {
            VerifyAccess();
            ArgumentNullException.ThrowIfNull(operation);
            var database = State.Repository?.Collection.Database ??
                throw new InvalidOperationException("The catalog is unavailable.");
            return transactions.RunAsync(database, async token =>
            {
                VerifyAccess();
                var baseline = savedPropertyBaseline;
                CatalogTransactions.RestorePropertiesOnRollback(database, properties, original => properties = original);
                CatalogTransactions.OnRollback(database, () => savedPropertyBaseline = baseline);
                var result = await operation(token).ConfigureAwait(false);
                VerifyAccess();
                return result;
            }, onRollback, cancellationToken);
        }

        private PropertiesCollection? properties;
        private Dictionary<string, CatalogItemSave.CapturedValue>? savedPropertyBaseline;

        public PropertiesCollection Properties
        {
            get
            {
                VerifyAccess();
                return State.Repository is { } repository
                    ? DatabaseGate.Run(repository.Collection.Database, () => properties ??= LoadProperties())
                    : properties ??= LoadProperties();
            }
        }

        private PropertiesCollection LoadProperties()
        {
            var stored = host.GetApplicationState().PropertiesRepository?.ReadProperties();
            var loaded = stored is null
                ? new PropertiesCollection()
                : CatalogPropertiesProjection.ReadForPlugin(stored, host.ResolveSecretNames?.Invoke());
            savedPropertyBaseline = CatalogItemSave.Capture(loaded);
            return loaded;
        }

        public async Task SaveAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (transactions.IsActive || Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                Save();
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(Save, DispatcherPriority.Normal, cancellationToken);

            void Save()
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                VerifyAccess();
                cancellationToken.ThrowIfCancellationRequested();
                var state = host.GetApplicationState();
                var repository = state.PropertiesRepository ??
                    throw new InvalidOperationException("The catalog has no property storage.");
                var incoming = Properties;
                CatalogTransactions.Run(repository.Collection.Database, () =>
                {
                    VerifyAccess();
                    var existing = repository.ReadProperties();
                    var replacement = CatalogPropertySave.Merge(existing, incoming, host.ResolveSecretNames);
                    using var actor = ActionLogStore.BeginPluginAction(pluginId);
                    repository.Replace(replacement);
                    var updated = CatalogPropertiesProjection.ReadForPlugin(replacement, host.ResolveSecretNames?.Invoke());
                    var changed = savedPropertyBaseline is null ||
                        CatalogItemSave.HasChanges(updated, savedPropertyBaseline);
                    savedPropertyBaseline = CatalogItemSave.Capture(updated);
                    incoming.Clear();
                    foreach (var (key, value) in updated)
                    {
                        incoming[key] = value;
                    }

                    if (changed)
                    {
                        CatalogTransactions.AfterCommit(repository.Collection.Database, () =>
                        {
                            if (boundIdentity.Generation != host.CatalogGeneration) return;
                            state.HasUnsavedChanges = true;
                            state.NotifyCatalogPropertiesChanged();
                        });
                    }
                });
            }
        }

        public void VerifyAccess()
        {
            VerifyHandle();
            if (boundIdentity.Generation != host.CatalogGeneration) throw new CatalogSaveSourceChangedException();
        }

        private void VerifyHandle()
        {
            transactions.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
        }

        private IQueryable<CatalogItem>? query;

        private IQueryable<CatalogItem> Queryable
        {
            get
            {
                VerifyAccess();
                return query ??= CreateQuery();
            }
        }

        public Type ElementType => typeof(CatalogItem);
        public Expression Expression => Queryable.Expression;
        public IQueryProvider Provider => Queryable.Provider;
        public IEnumerator<CatalogItem> GetEnumerator() => Queryable.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            ((IAsyncEnumerable<CatalogItem>)Queryable).GetAsyncEnumerator(cancellationToken);

        private IQueryable<CatalogItem> CreateQuery()
        {
            var reader = host.CreateBoundReader(boundIdentity.Generation, () => !disposed,
                VerifyHandle, pluginId);
            var update = host.itemProperties.BindQueryUpdate(pluginId);
            return new CatalogDocumentQuery<CatalogItem>(new CatalogQueryProvider(reader, update is null ? null :
                (plan, values, token) =>
                {
                    VerifyHandle();
                    return update(plan, values, token);
                }), null);
        }

        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) =>
            Task.FromException(new UnauthorizedAccessException("Replacing the catalog is reserved for the host."));

        public async Task UpsertAsync(CatalogItem record, CancellationToken cancellationToken = default)
        {
            VerifyAccess();
            using var actor = ActionLogStore.BeginPluginAction(pluginId);
            await host.ResolveViewModel().UpsertCatalogItemAsync(host.GetApplicationState(), boundIdentity.Generation, pluginId,
                host.GetMutationSecretNames(pluginId), record, cancellationToken).ConfigureAwait(false);
        }

        public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
        {
            VerifyAccess();
            using var actor = ActionLogStore.BeginPluginAction(pluginId);
            return await host.ResolveViewModel().DeleteCatalogItemAsync(host.GetApplicationState(), boundIdentity.Generation, id,
                cancellationToken).ConfigureAwait(false);
        }

        private bool subscribed;
        private void SubscribeToCatalogState()
        {
            if (subscribed) return;
            host.GetApplicationState().Changed += OnCatalogStateChanged;
            subscribed = true;
        }

        private void OnCatalogStateChanged(object? sender, OpenCatalogChange args)
        {
            if (boundIdentity.Generation != host.CatalogGeneration) Dispose();
        }

        public void Dispose()
        {
            if (transactions.IsActive)
                throw new InvalidOperationException("The catalog cannot be disposed during its transaction.");
            if (subscribed) host.GetApplicationState().Changed -= OnCatalogStateChanged;
            subscribed = false;
            observer?.Dispose();
            disposed = true;
        }
    }

    private IReadOnlySet<string> GetMutationSecretNames(string pluginId) => new HashSet<string>(
        (ResolveSecretNames?.Invoke() is { } all ? all : Enumerable.Empty<string>()).Concat(
            sourceSecrets.TryGetValue(pluginId, out var names) ? names : Enumerable.Empty<string>()),
        StringComparer.OrdinalIgnoreCase);

    private OpenCatalogState GetApplicationState() => catalog;

    private string GetApplicationCatalogId()
    {
        const string suffix = "_catalog";
        var name = catalog.Repository?.Collection.Name;
        return name is not null && name.EndsWith(suffix, StringComparison.Ordinal)
            ? name[..^suffix.Length]
            : catalog.Identity.Id.ToString("N");
    }

    private ICatalog GetDisplayedCatalog(string pluginId)
    {
        var identity = catalog.Identity;
        return new DisplayedCatalogRepository(this, pluginId, identity, GetApplicationCatalogId());
    }

    private CatalogSnapshotReader CreateBoundReader(int generation, Func<bool> isAvailable,
        Action verifyAvailable, string pluginId) =>
        new(catalog, resolveSecretNames, generation, isAvailable,
            bindItem: itemProperties.BindItemSave(verifyAvailable, pluginId), verifyAccess: verifyAvailable);

    internal CatalogItem BindItem(CatalogItem item, CatalogDocumentRepository repository, int generation,
        Action? verifyAvailable = null, string? pluginId = null) =>
        itemProperties.BindItem(item, repository, generation, verifyAvailable, pluginId);

    private int CatalogGeneration => catalog.Generation;

    private bool HasCatalog => catalog.Repository is not null;

    private MainWindowViewModel ResolveViewModel() => resolveViewModel();
}

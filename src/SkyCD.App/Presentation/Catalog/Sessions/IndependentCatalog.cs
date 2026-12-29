using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;

using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Collections;

using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;

namespace SkyCD.Presentation.Catalog;

internal sealed class IndependentCatalog : IWorkingCatalogRepository, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
{
    private readonly OpenCatalogState state = new();
    private readonly DatabaseManager databases;
    private readonly CatalogPropertiesDocumentRepository propertyRepository;
    private readonly CatalogSnapshotReader snapshots;
    private readonly Func<IReadOnlySet<string>>? resolveSecretNames;
    private readonly CatalogTransactions transactions = new();
    private readonly SemaphoreSlim mutation = new(1, 1);
    private readonly FileStream ownership;
    private readonly string lockPath;
    private readonly bool temporary;
    private readonly string pluginId;
    private readonly Action<IndependentCatalog> released;
    private bool disposed;

    public IndependentCatalog(DatabaseManager databases, string id, string pluginId, bool temporary,
        Func<IReadOnlySet<string>>? resolveSecretNames, Action<IndependentCatalog> released)
    {
        Id = id;
        this.databases = databases;
        this.temporary = temporary;
        this.pluginId = pluginId;
        this.released = released;
        this.resolveSecretNames = resolveSecretNames;
        var database = databases.GetDatabase();
        var locks = Path.Combine(database.Config.Directory, "catalog-locks");
        Directory.CreateDirectory(locks);
        lockPath = Path.Combine(locks, id + ".lock");
        ownership = new FileStream(lockPath, FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            Repositories = new RepositoryManager(databases, null, CatalogCollectionNames.ForCatalog(id));
            propertyRepository = (CatalogPropertiesDocumentRepository)Repositories.For<CatalogPropertiesDocument>();
            propertyRepository.PrepareForStorage = document =>
                CatalogPropertyProtection.ProtectCatalogPropertiesForStorage(document, resolveSecretNames?.Invoke());
            var itemRepository = (CatalogDocumentRepository)Repositories.For<CatalogDocument>();
            itemRepository.PrepareForStorage = document =>
                CatalogPropertyProtection.ProtectCatalogItemForStorage(document, resolveSecretNames?.Invoke());
            state.Attach(itemRepository);
            snapshots = new CatalogSnapshotReader(state, resolveSecretNames, isAvailable: () => !disposed,
                bindItem: BindItemSave, verifyAccess: transactions.VerifyAccess);
        }
        catch
        {
            ownership.Dispose();
            throw;
        }
    }

    public string Id { get; }
    public string? FileName => null;
    public string? FileFormatId => null;
    public bool HasUnsavedChanges => false;
    public ICatalogItemsCollection Items => this;
    private CatalogItemObserver? observer;
    public event EventHandler<CatalogItem>? Changed
    {
        add => (observer ??= new CatalogItemObserver(state.Repository!.Collection, Queryable, this)).Changed += value;
        remove { if (observer is not null) observer.Changed -= value; }
    }
    public OpenCatalogState State => state;
    public RepositoryManager Repositories { get; }
    public bool IsTemporary => temporary;
    public void VerifyAccess()
    {
        transactions.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    Task<TResult> IQueryableCollection<CatalogItem, string>.InTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation, Func<Task>? onRollback, CancellationToken cancellationToken)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(operation);
        var database = propertyRepository.Collection.Database;
        return transactions.RunAsync(database, token =>
        {
            VerifyAccess();
            CatalogTransactions.RestorePropertiesOnRollback(database, properties, original => properties = original);
            return operation(token);
        }, onRollback, cancellationToken, mutation);
    }

    private SdkProperties? properties;

    public SdkProperties Properties
    {
        get
        {
            VerifyAccess();
            return DatabaseGate.Run(propertyRepository.Collection.Database, () =>
                properties ??= CatalogPropertiesProjection.ReadForPlugin(propertyRepository.ReadProperties(),
                    resolveSecretNames?.Invoke()));
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ownsMutation = !transactions.IsActive;
        if (ownsMutation) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            VerifyAccess();
            cancellationToken.ThrowIfCancellationRequested();
            var incoming = Properties;
            CatalogTransactions.Run(propertyRepository.Collection.Database, () =>
            {
                var existing = propertyRepository.ReadProperties();
                var replacement = CatalogPropertySave.Merge(existing, incoming, resolveSecretNames);
                using var actor = ActionLogStore.BeginPluginAction(pluginId);
                propertyRepository.Replace(replacement);
                var updated = CatalogPropertiesProjection.ReadForPlugin(replacement, resolveSecretNames?.Invoke());
                incoming.Clear();
                foreach (var (key, value) in updated)
                {
                    incoming[key] = value;
                }
            });
        }
        finally
        {
            if (ownsMutation) mutation.Release();
        }
    }

    private CatalogItem BindItemSave(CatalogItem item, CatalogDocumentRepository repository, int generation)
    {
        var save = CatalogItemSave.Create(item, repository, generation, state, resolveSecretNames,
            ensurePassword: null,
            verifyAvailable: VerifyAccess);
        return item.BindSave(async (current, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ownsMutation = !transactions.IsActive;
            if (ownsMutation) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                VerifyAccess();
                using var actor = ActionLogStore.BeginPluginAction(pluginId);
                await save.SaveAsync(current, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (ownsMutation) mutation.Release();
            }
        });
    }

    private IQueryable<CatalogItem>? query;

    private IQueryable<CatalogItem> Queryable
    {
        get
        {
            VerifyAccess();
            return query ??= new CatalogDocumentQuery<CatalogItem>(
                new CatalogQueryProvider(snapshots, preserveInsertionOrder: temporary), null);
        }
    }

    public Type ElementType => Queryable.ElementType;
    public System.Linq.Expressions.Expression Expression => Queryable.Expression;
    public IQueryProvider Provider => Queryable.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => Queryable.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        ((IAsyncEnumerable<CatalogItem>)Queryable).GetAsyncEnumerator(cancellationToken);

    public async Task UpsertAsync(CatalogItem record, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ownsMutation = !transactions.IsActive;
        if (ownsMutation) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            VerifyAccess();
            var repository = state.Repository!;
            CatalogTransactions.InBatch(repository.Collection.Database, () =>
            {
                using var actor = ActionLogStore.BeginPluginAction(pluginId);
                CatalogItemMutation.Upsert(repository, record, temporary, resolveSecretNames?.Invoke());
            });
        }
        finally { if (ownsMutation) mutation.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ownsMutation = !transactions.IsActive;
        if (ownsMutation) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            VerifyAccess();
            using var actor = ActionLogStore.BeginPluginAction(pluginId);
            var repository = state.Repository!;
            var deleted = false;
            CatalogTransactions.InBatch(repository.Collection.Database, () =>
            {
                var existing = repository.Get(id);
                if (existing is null) return;
                deleted = new CatalogEditSession(repository, null).DeleteEntry(id, null).Count > 0;
                CatalogSizeMaintenance.RecalculateAncestors(repository, [existing.ParentId]);
            });
            return deleted;
        }
        finally { if (ownsMutation) mutation.Release(); }
    }

    public async Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ownsMutation = !transactions.IsActive;
        if (ownsMutation) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            VerifyAccess();
            using var actor = ActionLogStore.BeginPluginAction(pluginId);
            if (temporary)
            {
                await ReplaceTemporaryAsync(documents, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await new CatalogItemReplacement(state, secretNames: resolveSecretNames?.Invoke()).ReplaceAsync(documents, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (ownsMutation) mutation.Release();
        }
    }

    private async Task ReplaceTemporaryAsync(IAsyncEnumerable<CatalogItem> records, CancellationToken cancellationToken)
    {
        var selected = await records.ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var ids = selected.Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        var childCounts = selected.Where(record => record.ParentId is not null && record.ParentId != record.Id)
            .GroupBy(record => record.ParentId!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => (long)group.Count(), StringComparer.Ordinal);
        var originalParents = new Dictionary<string, string?>(StringComparer.Ordinal);
        CatalogSnapshotReader.Capture? source = null;
        var staged = new List<CatalogItem>(selected.Length);
        foreach (var record in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = record;
            if (CatalogSnapshotReader.GetCapture(record) is { } capture &&
                capture.Documents.TryGetValue(record.Id, out var document))
            {
                if (capture.Generation != capture.State.Generation || !ReferenceEquals(capture.Repository, capture.State.Repository))
                    throw new CatalogSaveSourceChangedException();
                source ??= capture;
                if (!ReferenceEquals(source.Repository, capture.Repository)) throw new CatalogSaveSourceChangedException();
                output = CatalogItemProjection.Project(document,
                    CatalogItemProjection.SerializeTypedPropertiesForStorage(document,
                        document.Properties.ToDictionary(StringComparer.Ordinal)));
            }

            if (output.ParentId is { } parent && !ids.Contains(parent))
            {
                originalParents.Add(record.Id, parent);
                var properties = output.Properties.ToDictionary(StringComparer.Ordinal);
                properties.Remove("Path");
                output = output with { ParentId = null, Path = null, Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(properties) };
            }
            if (output.Kind == CatalogItemKind.File)
                output = output with { ChildrenCount = childCounts.GetValueOrDefault(output.Id) };
            staged.Add(output);
        }

        await new CatalogItemReplacement(state, allowArchiveParent: true, originalParents, resolveSecretNames?.Invoke()).ReplaceAsync(staged.ToAsyncEnumerable(), cancellationToken).ConfigureAwait(false);
        if (source is not null)
        {
            var sourceName = source.Repository.Collection.Name;
            const string suffix = "_catalog";
            var sourceRepositories = sourceName.EndsWith(suffix, StringComparison.Ordinal)
                ? new RepositoryManager(databases, null, CatalogCollectionNames.ForCatalog(sourceName[..^suffix.Length]))
                : new RepositoryManager(databases);
            CopyMetadata<CatalogPropertiesDocument>(sourceRepositories, document => document.Id);
        }
    }

    private void CopyMetadata<TDocument>(RepositoryManager source, Func<TDocument, string> getId) where TDocument : class, new()
    {
        var target = Repositories.For<TDocument>();
        var entries = source.For<TDocument>().GetAll();
        CatalogTransactions.InBatch(target.Collection.Database, () =>
        {
            foreach (var entry in target.GetAll()) target.Delete(getId(entry));
            foreach (var entry in entries) target.Save(getId(entry), entry);
        });
    }



    public void Dispose()
    {
        if (transactions.IsActive)
            throw new InvalidOperationException("The catalog cannot be disposed during its transaction.");
        mutation.Wait();
        try
        {
            if (disposed) return;
            observer?.Dispose();

            var repository = state.Repository!;
            try
            {
                DatabaseGate.Run(repository.Collection.Database, () =>
                {
                    disposed = true;
                    state.Attach(null);
                    if (temporary)
                    {
                        CatalogCollectionNames.DeleteTemporary(repository.Collection.Database, Id);
                    }
                });
            }
            finally
            {
                ownership.Dispose();
                released(this);
                if (temporary) File.Delete(lockPath);
            }
        }
        finally
        {
            mutation.Release();
        }
    }
}

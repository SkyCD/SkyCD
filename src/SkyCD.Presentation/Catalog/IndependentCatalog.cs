using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed class IndependentCatalog : ICatalogRepository
{
    private readonly OpenCatalogState state = new();
    private readonly CatalogSnapshotReader snapshots;
    private readonly SemaphoreSlim mutation = new(1, 1);
    private readonly FileStream ownership;
    private readonly string lockPath;
    private readonly bool temporary;
    private readonly Action<IndependentCatalog> released;
    private bool disposed;

    public IndependentCatalog(DatabaseManager databases, string id, bool temporary,
        Func<IReadOnlySet<string>>? resolveSecretNames, Action<IndependentCatalog> released)
    {
        Id = id;
        this.temporary = temporary;
        this.released = released;
        var database = databases.GetDatabase();
        var locks = Path.Combine(database.Config.Directory, "catalog-locks");
        Directory.CreateDirectory(locks);
        lockPath = Path.Combine(locks, id + ".lock");
        ownership = new FileStream(lockPath, FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            var repositories = new RepositoryManager(databases, null, CatalogCollectionNames.ForCatalog(id));
            state.Attach((CatalogDocumentRepository)repositories.For<CatalogDocument>());
            snapshots = new CatalogSnapshotReader(state, resolveSecretNames, isAvailable: () => !disposed);
        }
        catch
        {
            ownership.Dispose();
            throw;
        }
    }

    public string Id { get; }
    public IQueryable<CatalogRecord> QueryDocuments()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return new CatalogDocumentQuery<CatalogRecord>(new CatalogQueryProvider(snapshots), null);
    }

    public async Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
        CancellationToken cancellationToken = default)
    {
        await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            await new CatalogRecordReplacement(state).ReplaceAsync(documents, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            mutation.Release();
        }
    }

    public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record, CancellationToken cancellationToken = default) =>
        Task.FromException(new UnauthorizedAccessException("Live source tokens belong to the displayed catalog."));

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId, CancellationToken cancellationToken = default) =>
        Task.FromException(new UnauthorizedAccessException("Live source tokens belong to the displayed catalog."));

    public void Dispose()
    {
        mutation.Wait();
        try
        {
            if (disposed) return;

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

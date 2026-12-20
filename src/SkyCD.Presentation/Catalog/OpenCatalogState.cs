using SkyCD.Core.Catalog;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.Catalog;

/// <summary>
/// Tracks the catalog repository and on-disk path for the currently open catalog so host API adapters can
/// project entries and open plugin storage without depending on a specific window.
/// </summary>
public sealed class OpenCatalogState
{
    private string? path;
    private string? fileFormatId;
    private bool hasUnsavedChanges;
    private CatalogIdentity identity = new(Guid.NewGuid(), 0);

    internal sealed record CatalogIdentity(Guid Id, int Generation);

    internal CatalogIdentity Identity => Volatile.Read(ref identity);
    internal int Generation => Identity.Generation;

    /// <summary>Gets the repository of the open catalog, or null when no catalog is open.</summary>
    public CatalogDocumentRepository? Repository { get; private set; }

    /// <summary>Gets the repository of the open catalog's properties, or null when no catalog is open.</summary>
    public CatalogPropertiesDocumentRepository? PropertiesRepository { get; private set; }

    /// <summary>Gets the file name of the open catalog, or null when it has no backing file.</summary>
    public string? FileName
    {
        get
        {
            var current = path;
            if (string.IsNullOrWhiteSpace(current))
            {
                return null;
            }

            var fileName = System.IO.Path.GetFileName(current.Replace('\\', '/'));
            return string.IsNullOrWhiteSpace(fileName) ? current : fileName;
        }
    }

    /// <summary>Gets the ID of the file format that will be used to save the open catalog, or null when unknown.</summary>
    public string? FileFormatId
    {
        get => Volatile.Read(ref fileFormatId);
        internal set => Volatile.Write(ref fileFormatId, value);
    }

    /// <summary>Gets whether the open catalog has changes that have not been saved to its backing file.</summary>
    public bool HasUnsavedChanges
    {
        get => Volatile.Read(ref hasUnsavedChanges);
        internal set
        {
            if (Interlocked.Exchange(ref hasUnsavedChanges, value) == value)
            {
                return;
            }

            UnsavedChangesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal event EventHandler? UnsavedChangesChanged;
    internal event EventHandler? CatalogPropertiesChanged;

    internal void NotifyCatalogPropertiesChanged() => CatalogPropertiesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Gets or sets the on-disk path of the open catalog, or null when none is open.</summary>
    public string? Path
    {
        get => path;
        set
        {
            if (string.Equals(path, value, StringComparison.Ordinal))
            {
                return;
            }

            path = value;
            Changed?.Invoke(this, value is null ? OpenCatalogChange.Closed : OpenCatalogChange.Changed);
        }
    }

    /// <summary>Raised when the catalog opens, closes or its path changes.</summary>
    public event EventHandler<OpenCatalogChange>? Changed;

    internal event EventHandler? LiveSourceFoldersChanged;

    internal void NotifyLiveSourceFoldersChanged() => LiveSourceFoldersChanged?.Invoke(this, EventArgs.Empty);

    internal void NotifyDocumentsReplaced(Action<Type, Exception> reportFailure)
    {
        if (Changed is not { } subscribers)
        {
            return;
        }

        foreach (EventHandler<OpenCatalogChange> subscriber in subscribers.GetInvocationList())
        {
            try
            {
                subscriber(this, OpenCatalogChange.Changed);
            }
            catch (Exception exception)
            {
                reportFailure(subscriber.Method.DeclaringType ?? typeof(OpenCatalogState), exception);
            }
        }
    }

    internal void AdvanceGeneration()
    {
        CatalogIdentity previous;
        CatalogIdentity next;
        do
        {
            previous = Identity;
            next = new CatalogIdentity(Guid.NewGuid(), unchecked(previous.Generation + 1));
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref identity, next, previous), previous));
    }

    /// <summary>Attaches the repository of a newly opened catalog.</summary>
    public void Attach(CatalogDocumentRepository? repository)
    {
        var sameRepository = repository is not null && ReferenceEquals(Repository, repository);
        Repository = repository;
        PropertiesRepository = repository is null ? null : OpenPropertiesRepository(repository);
        if (!sameRepository && repository is not null && PropertiesRepository is not null)
        {
            LegacyCatalogTagMigration.MigrateWorkingCatalog(repository, PropertiesRepository);
        }
        if (sameRepository)
        {
            return;
        }

        AdvanceGeneration();
        FileFormatId = null;
        HasUnsavedChanges = false;
        Changed?.Invoke(this, repository is null ? OpenCatalogChange.Closed : OpenCatalogChange.Opened);
    }

    private static CatalogPropertiesDocumentRepository? OpenPropertiesRepository(CatalogDocumentRepository catalog)
    {
        try
        {
            var catalogCollection = catalog.Collection;
            if (catalogCollection is null)
            {
                return null;
            }

            var mapping = typeof(CatalogPropertiesDocument)
                .GetCustomAttributes(typeof(CouchbaseDocument), inherit: false)
                .OfType<CouchbaseDocument>()
                .FirstOrDefault();
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.CollectionName))
            {
                return null;
            }

            var name = CatalogCollectionNames.Sibling(catalogCollection.Name, typeof(CatalogPropertiesDocument),
                mapping.CollectionName);
            var database = catalogCollection.Database;
            var collection = database.GetCollection(name, global::Couchbase.Lite.Collection.DefaultScopeName)
                ?? database.CreateCollection(name, global::Couchbase.Lite.Collection.DefaultScopeName);
            var repository = new CatalogPropertiesDocumentRepository();
            repository.Initialize(typeof(CatalogPropertiesDocument), name, collection);
            return repository;
        }
        catch
        {
            return null;
        }
    }
}

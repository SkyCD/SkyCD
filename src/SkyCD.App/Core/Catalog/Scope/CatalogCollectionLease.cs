using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Couchbase.Lite;
using CblDatabase = Couchbase.Lite.Database;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;

namespace SkyCD.Core.Catalog.Scope;

/// <summary>Reserves one persistent application catalog identifier until the database owner shuts down.</summary>
internal sealed class CatalogCollectionLease : IDisposable
{
    private readonly FileStream ownership;
    private readonly int slot;

    private CatalogCollectionLease(string databaseDirectory, int slot, FileStream ownership)
    {
        DatabaseDirectory = databaseDirectory;
        this.slot = slot;
        this.ownership = ownership;
        Prefix = "app" + slot.ToString("X8", CultureInfo.InvariantCulture);
    }

    public string DatabaseDirectory { get; }
    public string Prefix { get; }

    public static CatalogCollectionLease Acquire(string databaseDirectory)
    {
        var locks = Path.Combine(databaseDirectory, "catalog-locks");
        Directory.CreateDirectory(locks);
        for (var slot = 0; ; slot++)
        {
            var path = Path.Combine(locks, "app" + slot.ToString("X8", CultureInfo.InvariantCulture) + ".lock");
            try
            {
                var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return new CatalogCollectionLease(databaseDirectory, slot, stream);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another application owns this identifier. Try another persistent working catalog.
            }
        }
    }

    public void Initialize(CblDatabase database)
    {
        DatabaseGate.Run(database, () =>
        {
            var stateName = CatalogCollectionNames.Prefix(Prefix, "catalog_state");
            var state = database.GetCollection(stateName, Collection.DefaultScopeName)
                ?? database.CreateCollection(stateName, Collection.DefaultScopeName);
            using var existing = state.GetDocument(CatalogWorkingStateDocument.DocumentId);
            if (existing is not null)
            {
                return;
            }

            var sourceCollections = slot == 0 ? CatalogCollectionNames.OwnedNames
                .Where(name => name != "catalog_state")
                .Select(name => (Name: name, Source: database.GetCollection(name, Collection.DefaultScopeName)))
                .Where(entry => entry.Source is not null)
                .Select(entry => (Source: entry.Source!, Target: GetTarget(entry.Name))).ToArray() : [];

            DatabaseGate.InBatch(database, () =>
            {
                foreach (var (source, target) in sourceCollections)
                {
                    using var query = QueryBuilder.Select(SelectResult.Expression(Meta.ID)).From(DataSource.Collection(source));
                    using var results = query.Execute();
                    foreach (var result in results)
                    {
                        var id = result.GetString("id");
                        if (id is null) continue;
                        using var document = source.GetDocument(id);
                        if (document is null) continue;
                        using var copy = new MutableDocument(document.Id, document.ToDictionary());
                        target.Save(copy);
                    }
                }

                using var workingState = new MutableDocument(CatalogWorkingStateDocument.DocumentId);
                workingState.SetString(nameof(CatalogWorkingStateDocument.Id), CatalogWorkingStateDocument.DocumentId);
                if (slot == 0)
                {
                    using var options = database.GetCollection("settings", Collection.DefaultScopeName)
                        ?.GetDocument(AppOptionsDocument.DocumentId);
                    workingState.SetString(nameof(CatalogWorkingStateDocument.LastOpenedCatalogPath),
                        options?.GetString(nameof(AppOptionsDocument.LastOpenedCatalogPath)));
                }

                state.Save(workingState);
            });
        });

        Collection GetTarget(string name)
        {
            var targetName = CatalogCollectionNames.Prefix(Prefix, name);
            return database.GetCollection(targetName, Collection.DefaultScopeName)
                ?? database.CreateCollection(targetName, Collection.DefaultScopeName);
        }
    }

    public void Dispose() => ownership.Dispose();
}

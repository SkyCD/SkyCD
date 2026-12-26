using System;
using System.Collections.Generic;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Documents.Repository;

/// <summary>Stores an initialization marker separately from each managed Options list's entries.</summary>
internal static class OptionsListPersistence
{
    private const string StateCollectionName = "options_list_state";

    public static void EnsureDefaults<TDocument>(RepositoryBase<TDocument> repository, Action seedDefaults)
        where TDocument : class, new()
    {
        var database = repository.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            if (!IsInitialized(repository.Collection) && repository.GetAll().Count == 0)
            {
                seedDefaults();
            }
        });
    }

    public static bool IsInitialized(Collection collection)
    {
        var state = collection.Database.GetCollection(StateCollectionName, Collection.DefaultScopeName);
        using var marker = state?.GetDocument(collection.Name);
        return marker is not null;
    }

    /// <summary>Commits the replacement and its marker together, even when the replacement is empty.</summary>
    public static void ReplaceAll<TDocument>(
        RepositoryBase<TDocument> repository, IReadOnlyList<TDocument> replacements, Func<TDocument, string> getId)
        where TDocument : class, new()
    {
        var collection = repository.Collection;
        var database = collection.Database;
        DatabaseGate.Run(database, () =>
        {
            var existing = repository.GetAll();
            var state = database.GetCollection(StateCollectionName, Collection.DefaultScopeName)
                ?? database.CreateCollection(StateCollectionName, Collection.DefaultScopeName);

            DatabaseGate.InBatch(database, () =>
            {
                foreach (var entry in existing)
                {
                    var id = getId(entry);
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    using var document = collection.GetDocument(id);
                    if (document is not null) collection.Delete(document);
                }

                foreach (var replacement in replacements)
                {
                    repository.Save(getId(replacement), replacement);
                }

                using var marker = new MutableDocument(collection.Name);
                state.Save(marker);
            });
        });
    }
}

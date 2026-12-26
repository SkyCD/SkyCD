using SkyCD.Documents.Repository;
using SkyCD.Documents;
using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents.Collections;
using System.Threading;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Core.Catalog.Persistence;

public class CatalogDocumentRepository : TreeRepository<CatalogDocument>
{
    public const string QueryResultName = "queryDocument";

    public IReadOnlyList<CatalogDocument> ReadQueryResults(IResultSet results, CancellationToken cancellationToken) =>
        ReadResults(results, QueryResultName, cancellationToken);

    public Func<CatalogDocument, CatalogDocument>? PrepareForStorage { get; set; }

    public override void Initialize(Type documentType, string collectionName, Collection collection)
    {
        base.Initialize(documentType, collectionName, collection);
        ActionLogStore.Initialize(collection);
    }

    public override void Save(string id, CatalogDocument value) =>
        Save(id, value, ActionLogOperation.Updated);

    public void Save(string id, CatalogDocument value, ActionLogOperation existingAction) =>
        ActionLogStore.Mutate(Collection, typeof(CatalogItem), id, () => SaveDocument(id, value), existingAction);

    public override bool Delete(string id)
    {
        var deleted = false;
        ActionLogStore.Mutate(Collection, typeof(CatalogItem), id, () => deleted = base.Delete(id));
        return deleted;
    }

    private void SaveDocument(string id, CatalogDocument value)
    {
        var prepared = PrepareForStorage?.Invoke(value) ?? value;
        var storageProperties = CatalogPropertyModelRegistry.SerializeCollectionForStorage(prepared.Properties);
        var storageDocument = ReferenceEquals(storageProperties, prepared.Properties)
            ? prepared
            : prepared.WithStorageProperties(storageProperties);
        var blobs = storageDocument.Properties.Where(property => property.Value is Blob).ToArray();
        if (blobs.Length == 0)
        {
            base.Save(id, storageDocument);
            return;
        }

        DatabaseGate.Run(Collection.Database, () =>
        {
            var properties = new PropertiesCollection(storageDocument.Properties.ToDictionary(
                property => property.Key, property => property.Value is Blob ? null : property.Value, StringComparer.Ordinal));
            using var stored = storageDocument.WithStorageProperties(properties).ToMutableDocument(id);
            var storedProperties = stored.GetDictionary(nameof(CatalogDocument.Properties))!;
            foreach (var (name, value) in blobs)
            {
                storedProperties.SetBlob(name, (Blob)value!);
            }
            Collection.Save(stored);
        });
    }

    public IReadOnlyList<CatalogDocument> CreateDefaultEntries()
    {
        return
        [
            new CatalogDocument
            {
                Id = "library",
                Name = "Library",
                ParentId = null,
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 3L
            },
            new CatalogDocument
            {
                Id = "movies",
                Name = "Movies",
                ParentId = "library",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 128L
            },
            new CatalogDocument
            {
                Id = "music",
                Name = "Music",
                ParentId = "library",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 340L
            },
            new CatalogDocument
            {
                Id = "projects",
                Name = "Projects",
                ParentId = "library",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 56L
            },
            new CatalogDocument
            {
                Id = "interstellar",
                Name = "Interstellar.mkv",
                ParentId = "movies",
                Type = CatalogDocumentType.Media,
                Size = 12100000000L,
                ChildrenCount = 0L
            },
            new CatalogDocument
            {
                Id = "arrival",
                Name = "Arrival.mkv",
                ParentId = "movies",
                Type = CatalogDocumentType.Media,
                Size = 9400000000L,
                ChildrenCount = 0L
            },
            new CatalogDocument
            {
                Id = "classical-collection",
                Name = "Classical Collection",
                ParentId = "music",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 42L
            },
            new CatalogDocument
            {
                Id = "concert-2025",
                Name = "Concert-2025.flac",
                ParentId = "music",
                Type = CatalogDocumentType.Media,
                Size = 414000000L,
                ChildrenCount = 0L
            },
            new CatalogDocument
            {
                Id = "skycd-v3",
                Name = "SkyCD v3",
                ParentId = "projects",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 11L
            },
            new CatalogDocument
            {
                Id = "plugin-benchmarks",
                Name = "Plugin Benchmarks",
                ParentId = "projects",
                Type = CatalogDocumentType.Folder,
                Size = 0L,
                ChildrenCount = 6L
            }
        ];
    }
}
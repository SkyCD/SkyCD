using SkyCD.Documents;
using System;
using System.Collections.Generic;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents.Collections;
using SkyCD.SDK.Database.ActionLog;

namespace SkyCD.Core.Catalog.Persistence;

public sealed class CatalogPropertiesDocumentRepository : AuditedCatalogRepository<CatalogPropertiesDocument>
{
    public Func<CatalogPropertiesDocument, CatalogPropertiesDocument>? PrepareForStorage { get; set; }

    public PropertiesCollection ReadProperties() =>
        Get(CatalogPropertiesDocument.DocumentId) is { } document
            ? new PropertiesCollection(document.Properties)
            : new PropertiesCollection();

    public IReadOnlyCollection<string> Replace(PropertiesCollection properties)
    {
        var merged = new PropertiesCollection();
        var existing = Get(CatalogPropertiesDocument.DocumentId);
        foreach (var (key, value) in properties)
        {
            if (properties.TryGetOriginalStoredValue(key, out var ownBaseline))
            {
                merged.SetHydratedValue(key, value, hasBaseline: true, baseline: ownBaseline);
            }
            else if (existing is not null &&
                     existing.Properties.TryGetOriginalStoredValue(key, out var baseline))
            {
                merged.SetHydratedValue(key, value, hasBaseline: true, baseline: baseline);
            }
            else
            {
                merged[key] = value;
            }
        }

        var document = new CatalogPropertiesDocument { Properties = merged };
        var malformedKeys = document.Properties.MalformedTypedPropertyKeys;
        SaveProperties(CatalogPropertiesDocument.DocumentId, document, ActionLogOperation.Replaced);
        return malformedKeys;
    }

    public override void Save(string id, CatalogPropertiesDocument value) => SaveProperties(id, value, ActionLogOperation.Updated);

    private void SaveProperties(string id, CatalogPropertiesDocument value, ActionLogOperation existingAction)
    {
        var prepared = PrepareForStorage?.Invoke(value) ?? value;
        var storageProperties = CatalogPropertyModelRegistry.SerializeCatalogCollectionForStorage(prepared.Properties);
        var storageDocument = ReferenceEquals(storageProperties, prepared.Properties)
            ? prepared
            : prepared.WithStorageProperties(storageProperties);
        base.Save(id, storageDocument, existingAction);
    }
}

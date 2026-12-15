using System;
using System.Linq;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogSession(OpenCatalogState catalog) : ICatalogSession
{
    private EventHandler? changed;

    public bool IsOpen => catalog.Repository is not null;

    public event EventHandler? Changed
    {
        add
        {
            if (changed is null)
            {
                catalog.Changed += OnCatalogChanged;
            }

            changed += value;
        }
        remove
        {
            changed -= value;
            if (changed is null)
            {
                catalog.Changed -= OnCatalogChanged;
            }
        }
    }

    private void OnCatalogChanged(object? sender, OpenCatalogChange change) => changed?.Invoke(this, EventArgs.Empty);

    public void EnsureStatus(CatalogStatusDefinition status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (catalog.Repository?.Collection.Database is not { } database ||
            Attribute.GetCustomAttribute(typeof(StatusVariantDocument), typeof(CouchbaseDocument))
                is not CouchbaseDocument mapping)
        {
            return;
        }

        var collection = database.GetCollection(mapping.CollectionName, Collection.DefaultScopeName)
            ?? database.CreateCollection(mapping.CollectionName, Collection.DefaultScopeName);
        var repository = new StatusVariantDocumentRepository();
        repository.Initialize(typeof(StatusVariantDocument), mapping.CollectionName, collection);
        repository.EnsureOptionalStatus(new StatusVariantDocument
        {
            Id = status.Id,
            Name = status.Name,
            IconGlyph = status.IconGlyph ?? string.Empty,
            IconColor = status.IconColor ?? "#FFFFFF",
            ItemTypes = status.EntryKinds.Select(static kind => kind switch
            {
                CatalogRecordKind.Media => CatalogDocumentType.Media,
                CatalogRecordKind.File => CatalogDocumentType.File,
                CatalogRecordKind.Folder => CatalogDocumentType.Folder,
                CatalogRecordKind.NetworkFolder => CatalogDocumentType.NetworkFolder,
                CatalogRecordKind.NetworkResource => CatalogDocumentType.NetworkResource,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            }).ToArray()
        });
    }
}

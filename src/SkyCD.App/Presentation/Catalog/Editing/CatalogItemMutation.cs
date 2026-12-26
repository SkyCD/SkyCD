using System;
using System.Collections.Generic;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogItemMutation
{
    public static void Upsert(CatalogDocumentRepository repository, CatalogItem record, bool allowArchiveParent = false, IReadOnlySet<string>? secretNames = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
        if (record.Name is null || (!allowArchiveParent && (string.IsNullOrWhiteSpace(record.Name) || record.Size < 0)) ||
            !Enum.IsDefined(record.Kind) ||
            !Enum.IsDefined(record.ContentsState) || record.SourceFilePath is not null)
            throw new InvalidCatalogItemStreamException();
        var parentId = record.ParentId;
        var visited = new HashSet<string>(StringComparer.Ordinal) { record.Id };
        while (parentId is not null)
        {
            if (!visited.Add(parentId) || repository.Get(parentId) is not { } parent || !IsContainer(parent, allowArchiveParent))
                throw new InvalidCatalogItemStreamException();
            parentId = parent.ParentId;
        }
        var existing = repository.Get(record.Id);
        if (record.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId) is { } sourceRecordId &&
            !Equals(existing?.Properties.GetValueOrDefault(KnownPropertyKeys.LiveSourceRecordId), sourceRecordId))
            throw new InvalidCatalogItemStreamException();
        var document = CatalogItemProjection.Import(record);
        if (!IsContainer(document, allowArchiveParent) && repository.GetChildrenOf(record.Id).Count > 0)
            throw new InvalidCatalogItemStreamException();
        if (existing is not null)
        {
            foreach (var (key, value) in existing.Properties)
                if (CatalogPropertyProtection.IsEncrypted(value) || CatalogPropertyProtection.ContainsEncryptedField(key, value))
                    document.Properties[key] = value;
        }
        var prepared = CatalogPropertyProtection.ProtectCatalogItemForStorage(document, secretNames);
        repository.Save(record.Id, prepared, ActionLogOperation.Replaced);
        repository.InvalidateSnapshot();
        CatalogSizeMaintenance.RecalculateAncestors(repository, [record.ParentId, existing?.ParentId]);
    }

    private static bool IsContainer(CatalogDocument document, bool allowArchiveParent) =>
        DropDestination.IsContainer(document.Type) || allowArchiveParent && document.Type == CatalogDocumentType.File && document.ChildrenCount > 0;
}

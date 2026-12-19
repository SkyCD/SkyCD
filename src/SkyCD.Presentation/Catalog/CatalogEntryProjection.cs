using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.Catalog;

/// <summary>
/// Projects the open host catalog into the domain-neutral <see cref="CatalogEntry"/> model so a plugin can
/// read entries without referencing the host document type.
/// </summary>
public static class CatalogEntryProjection
{
    public static IReadOnlyList<CatalogEntry> ProjectAll(IReadOnlyList<CatalogDocument> documents)
    {
        var byId = documents.ToDictionary(static document => document.Id, StringComparer.Ordinal);
        return documents.Select(document => Project(document, byId)).ToArray();
    }

    /// <summary>Projects a stored document into the domain-neutral plugin read model.</summary>
    public static CatalogEntry Project(CatalogDocument document, IReadOnlyDictionary<string, CatalogDocument> byId) =>
        new(
            document.Id,
            document.Name,
            BuildPath(document, byId),
            document.ParentId,
            MapKind(document.Type),
            document.Size,
            document.Properties.Where(property => !InternetSourceRefreshSettings.IsCredentialStorageProperty(property.Key))
                .ToDictionary(
                static property => property.Key,
                static property =>
                {
                    var value = CatalogPropertyProtection.Read(property.Key, property.Value);
                    return CatalogPropertyProtection.IsEncrypted(value) ? string.Empty : CatalogPropertyText.Format(value);
                },
                StringComparer.Ordinal));

    internal static string BuildPath(CatalogDocument document, IReadOnlyDictionary<string, CatalogDocument> byId)
    {
        var segments = new List<string>();
        var current = document;
        for (var depth = 0; current is not null && depth < 256; depth++)
        {
            segments.Add(current.Name);
            current = current.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent)
                ? parent
                : null;
        }

        segments.Reverse();
        return "/" + string.Join("/", segments);
    }

    private static CatalogEntryKind MapKind(CatalogDocumentType type) => type switch
    {
        CatalogDocumentType.Folder or CatalogDocumentType.NetworkFolder => CatalogEntryKind.Folder,
        CatalogDocumentType.File => CatalogEntryKind.File,
        CatalogDocumentType.Media => CatalogEntryKind.Media,
        _ => CatalogEntryKind.Other
    };
}

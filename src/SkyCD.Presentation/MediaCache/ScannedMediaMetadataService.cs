using SkyCD.Documents.Collections;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Stages plugin metadata for scanned media roots and their existing children.</summary>
public sealed class ScannedMediaMetadataService(IMediaRootMetadataProvider provider)
{
    public bool CanCollect => provider.HasProviders;

    public async Task CollectAsync(IReadOnlyList<CatalogDocument> documents,
        Action<CatalogDocument, PropertiesCollection> publish, CancellationToken cancellationToken)
    {
        var childrenByParent = documents.Where(document => document.Type == CatalogDocumentType.File &&
            document.ParentId is not null).ToLookup(document => document.ParentId!, StringComparer.Ordinal);
        foreach (var root in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (root.Type == CatalogDocumentType.File) continue;

            var children = childrenByParent[root.Id].ToLookup(child => child.Name, StringComparer.Ordinal);
            // A scan without extended directory properties can still have local file addresses.
            var location = childrenByParent[root.Id]
                .Select(child => child.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ? value as string : null)
                .FirstOrDefault(path => path is not null && Path.IsPathFullyQualified(path));
            using var target = MediaRootInputFactory.FromCatalogRoot(root,
                location is null ? null : Path.GetDirectoryName(location));

            if (string.IsNullOrWhiteSpace(target.Path)) continue;
            var captures = await provider.CaptureAsync(target,
                MediaRootInputFactory.GatheringProperties(root.Properties, root.Name), cancellationToken).ConfigureAwait(false);

            foreach (var captured in captures)
            {
                // Root-only providers have already supplied their properties during traversal.
                if (captured.IndexedItems.Count == 0) continue;

                if (captured.Properties.Count > 0)
                    publish(root, CatalogMetadataProperties.Create(captured.Properties));
                foreach (var item in captured.IndexedItems)
                {
                    if (item.Properties is not { Count: > 0 } properties) continue;
                    foreach (var child in children[item.Name])
                        publish(child, CatalogMetadataProperties.Create(properties));
                }
            }
        }

    }
}

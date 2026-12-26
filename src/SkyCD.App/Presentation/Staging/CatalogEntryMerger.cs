using SkyCD.Core.Catalog.Writing;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;

namespace SkyCD.Presentation.Staging;

public sealed class CatalogEntryMerger
{
    private const string ContentsStatePropertyKey = "ContentsState";
    private const string ScanErrorSummaryPropertyKey = "ScanErrorSummary";

    /// <summary>
    /// Merges staged scanned documents into the existing catalog document set.
    /// Preserves stable existing document IDs and user-managed metadata (Comments, Tags, Rating, Status, Custom Properties).
    /// </summary>
    public IReadOnlyList<CatalogDocument> Merge(
        IReadOnlyList<CatalogDocument> stagedDocuments,
        IReadOnlyList<CatalogDocument> existingDocuments,
        bool preserveUserMetadata = true,
        bool isIncomplete = false,
        string? errorSummary = null)
    {
        ArgumentNullException.ThrowIfNull(stagedDocuments);
        ArgumentNullException.ThrowIfNull(existingDocuments);

        if (stagedDocuments.Count == 0)
        {
            return [];
        }

        if (existingDocuments.Count == 0 && !isIncomplete)
        {
            return stagedDocuments;
        }

        // Map existing documents by (ParentId, Name) and Id
        var existingByParentAndName = new Dictionary<(string? ParentId, string Name), CatalogDocument>();
        var existingById = existingDocuments.ToDictionary(d => d.Id, StringComparer.Ordinal);

        foreach (var doc in existingDocuments)
        {
            var key = (doc.ParentId, doc.Name);
            existingByParentAndName.TryAdd(key, doc);
        }

        // Map old staged ID -> resolved (existing or preserved) ID
        var idRemap = new Dictionary<string, string>(StringComparer.Ordinal);
        var mergedResult = new List<CatalogDocument>(stagedDocuments.Count);

        foreach (var staged in stagedDocuments)
        {
            // Resolve ParentId if parent was remapped
            var effectiveParentId = staged.ParentId;
            if (effectiveParentId is not null && idRemap.TryGetValue(effectiveParentId, out var remappedParentId))
            {
                effectiveParentId = remappedParentId;
            }

            var effectiveState = isIncomplete
                ? CatalogContentsState.Incomplete
                : staged.ContentsState;

            var matchKey = (effectiveParentId, staged.Name);
            var hasLiveSourceIdentity = staged.Properties.ContainsKey(CatalogItemProjection.SourceTypeProperty) ||
                staged.Properties.ContainsKey(MainWindowViewModel.LiveSourceOwner);
            var existing = hasLiveSourceIdentity ? existingById.GetValueOrDefault(staged.Id) : existingByParentAndName.GetValueOrDefault(matchKey);
            if (existing is not null)
            {
                idRemap[staged.Id] = existing.Id;

                var completedRetry = effectiveState == CatalogContentsState.Known &&
                    existing.ContentsState == CatalogContentsState.Incomplete;
                var props = MergeProperties(staged.Properties, existing.Properties, preserveUserMetadata);
                if (completedRetry)
                {
                    props.Remove(ContentsStatePropertyKey);
                    props.Remove(ScanErrorSummaryPropertyKey);
                }
                else if (isIncomplete)
                {
                    props[ContentsStatePropertyKey] = CatalogContentsState.Incomplete.ToString();
                    if (!string.IsNullOrEmpty(errorSummary))
                    {
                        props[ScanErrorSummaryPropertyKey] = errorSummary;
                    }
                }

                var merged = new CatalogDocument
                {
                    Id = existing.Id,
                    Name = staged.Name,
                    ParentId = effectiveParentId,
                    Type = staged.Type,
                    Size = staged.Size,
                    ChildrenCount = staged.Type == CatalogDocumentType.File && existing.Type == CatalogDocumentType.File &&
                        staged.ChildrenCount == 0 ? existing.ChildrenCount : staged.ChildrenCount,
                    ContentsState = completedRetry || effectiveState != CatalogContentsState.Known
                        ? effectiveState
                        : existing.ContentsState,
                    Status = preserveUserMetadata ? (existing.Status ?? staged.Status) : staged.Status,
                    UnresolvedAscdStatus = preserveUserMetadata
                        ? existing.UnresolvedAscdStatus ?? staged.UnresolvedAscdStatus
                        : staged.UnresolvedAscdStatus,
                    Properties = props
                };

                mergedResult.Add(merged);
            }
            else
            {
                idRemap[staged.Id] = staged.Id;

                var props = new PropertiesCollection(staged.Properties);
                if (isIncomplete)
                {
                    props[ContentsStatePropertyKey] = CatalogContentsState.Incomplete.ToString();
                    if (!string.IsNullOrEmpty(errorSummary))
                    {
                        props[ScanErrorSummaryPropertyKey] = errorSummary;
                    }
                }

                var copy = new CatalogDocument
                {
                    Id = staged.Id,
                    Name = staged.Name,
                    ParentId = effectiveParentId,
                    Type = staged.Type,
                    Size = staged.Size,
                    ChildrenCount = staged.ChildrenCount,
                    ContentsState = effectiveState,
                    Status = staged.Status,
                    UnresolvedAscdStatus = staged.UnresolvedAscdStatus,
                    Properties = props
                };

                mergedResult.Add(copy);
            }
        }

        return mergedResult;
    }

    private static PropertiesCollection MergeProperties(
        PropertiesCollection stagedProps,
        PropertiesCollection existingProps,
        bool preserveUserMetadata)
    {
        var result = new PropertiesCollection(stagedProps);

        if (preserveUserMetadata)
        {
            foreach (var (key, value) in existingProps)
            {
                // Scan evidence is refreshed with the source, including when it is no longer available.
                if (string.Equals(key, CatalogDocument.SizeKnownPropertyKey, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "OpenSubtitlesHash",
                        StringComparison.OrdinalIgnoreCase) ||
                    key.Equals(KnownPropertyKeys.MimeType,
                        StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("ScannedImdbId", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("ScannedAniDbId", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("ScannedAnimeNewsNetworkId", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // If existing has a custom user property that scanner didn't populate, preserve it
                if (!result.ContainsKey(key))
                {
                    result[key] = value;
                }
            }
        }

        return result;
    }
}

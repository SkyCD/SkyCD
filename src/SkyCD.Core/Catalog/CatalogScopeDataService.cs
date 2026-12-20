using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Catalog;

/// <summary>
/// Collects host-owned catalog-scope data present in the open catalog that file formats may not be able
/// to store. Defaults that the host recreates on open are excluded so only real data is reported.
/// </summary>
public static class CatalogScopeDataService
{
    private const int SampleSize = 3;
    public const string TagDefinitionsCategory = "tags";
    public const string TagDefinitionsName = "tagDefinitions";

    public static IReadOnlyList<FileFormatDataLossItem> Collect(
        IReadOnlyList<VirtualCollectionDocument> collections,
        IReadOnlyList<StatusVariantDocument> statuses,
        IReadOnlyList<TagDocument> tags)
    {
        var items = new List<FileFormatDataLossItem>();

        if (collections.Count > 0)
        {
            items.Add(new FileFormatDataLossItem(
                FileFormatDataLossCategories.Collections,
                "virtualCollections",
                collections.Count,
                Sample(collections.Select(static collection => collection.Name))));
        }

        if (tags.Count > 0)
        {
            items.Add(new FileFormatDataLossItem(
                TagDefinitionsCategory,
                TagDefinitionsName,
                tags.Count,
                Sample(tags.Select(static tag => tag.Name))));
        }

        var defaultStatusIds = new HashSet<string>(
            new SkyCD.Documents.Repository.StatusVariantDocumentRepository().CreateDefaultEntries()
                .Select(static status => status.Id),
            StringComparer.OrdinalIgnoreCase);
        var customStatuses = statuses.Where(status => !defaultStatusIds.Contains(status.Id)).ToList();
        if (customStatuses.Count > 0)
        {
            items.Add(new FileFormatDataLossItem(
                FileFormatDataLossCategories.Statuses,
                "statusDefinitions",
                customStatuses.Count,
                Sample(customStatuses.Select(static status => status.Name))));
        }

        return items;
    }

    private static string? Sample(IEnumerable<string?> names)
    {
        var sample = names
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Take(SampleSize)
            .ToList();
        return sample.Count == 0 ? null : string.Join(", ", sample);
    }
}

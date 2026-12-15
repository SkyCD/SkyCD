using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Applies the catalog effects a media plugin asked for through its schema roles: a preferred display name
/// for the browser and writer tags for newly published files. Both are derived from captured cache records,
/// so they keep working offline and never rewrite the catalogued file name.
/// </summary>
public partial class MainWindowViewModel
{
    private static void ApplyPreferredNames(IReadOnlyList<CatalogDocument> items)
    {
        foreach (var item in items)
        {
            item.SetDisplayName(item.Properties.GetValueOrDefault(KnownPropertyKeys.PreferredName) as string);
        }
    }

    /// <summary>
    /// Creates and assigns tags published by a plugin for the files just added. An entry that already carries
    /// any tag is left alone, so a user's own tagging decisions are never revisited by a later scan.
    /// </summary>
    private bool ApplyPluginTags(IReadOnlyList<CatalogDocument> published)
    {
        if (tagService is null) return false;

        var tagIdsByName = tagService.GetTags()
            .Where(tag => !string.IsNullOrWhiteSpace(tag.Name) && !string.IsNullOrWhiteSpace(tag.Id))
            .GroupBy(tag => tag.Name!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);

        var applied = false;
        foreach (var entry in published)
        {
            if (entry.Type != CatalogDocumentType.File || HasAnyTag(entry) ||
                entry.Properties.GetValueOrDefault(KnownPropertyKeys.Tags) is not string tags)
            {
                continue;
            }

            var names = tags.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(32);
            var tagIds = new List<string>();
            foreach (var name in names)
            {
                if (!tagIdsByName.TryGetValue(name, out var tagId))
                {
                    try
                    {
                        tagId = tagService.CreateTag(name).Id;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    tagIdsByName[name] = tagId;
                }

                tagIds.Add(tagId);
            }

            if (tagIds.Count == 0)
            {
                continue;
            }

            tagService.AssignTags([entry.Id], tagIds);
            applied = true;
        }

        if (applied)
        {
            RefreshTagsMenuItems();
        }

        return applied;
    }

    private static bool HasAnyTag(CatalogDocument entry) =>
        entry.Properties.TryGetValue(SkyCD.Presentation.Tags.CatalogTagService.TagsPropertyKey, out var raw) &&
        raw is System.Collections.IEnumerable values &&
        values.Cast<object?>().Any(value => !string.IsNullOrWhiteSpace(value?.ToString()));
}

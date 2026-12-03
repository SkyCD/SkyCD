using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.App;

internal static class CatalogPropertyCollisionLoss
{
    internal const string Field = "propertyNameCollisions";

    internal static IReadOnlyList<FileFormatDataLossItem> Assess(IReadOnlyList<CatalogDocument> documents)
    {
        var affected = 0;
        var samples = new List<string>(3);
        foreach (var document in documents)
        {
            if (document.Properties.Count < 2)
            {
                continue;
            }

            // Read the original names before the save projection folds them.
            var collision = document.Properties.GroupBy(property => property.Key, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Skip(1).Any());
            if (collision is null)
            {
                continue;
            }

            affected++;
            if (samples.Count < 3)
            {
                samples.Add($"{document.Name} ({string.Join(" / ", collision.Select(property => property.Key))})");
            }
        }

        return affected == 0
            ? []
            : [new FileFormatDataLossItem(FileFormatDataLossCategories.Entries, Field, affected, string.Join(", ", samples))];
    }
}

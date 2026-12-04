using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogPropertyCollisionLoss
{
    internal const string Field = "propertyNameCollisions";
    internal const string OlderReaderField = "propertyNameOlderReaderCompatibility";
    internal const string OlderReaderUncheckedField = "propertyNameOlderReaderCompatibilityUnchecked";

    private const int OlderReaderComparisonBudget = 500_000;
    private const int MaximumCachedPairs = 4096;

    // Older readers used the active culture's comparer. Include every collation available on this runtime.
    private static readonly Lazy<StringComparer[]> OlderReaderComparers = new(() =>
        CultureInfo.GetCultures(CultureTypes.AllCultures)
            .GroupBy(culture => culture.CompareInfo.Name, StringComparer.Ordinal)
            .Select(group => StringComparer.Create(group.First(), ignoreCase: true))
            .ToArray());

    internal static IReadOnlyList<FileFormatDataLossItem> Assess(IReadOnlyList<CatalogDocument> documents,
        bool preservesExactNames = false, int comparisonsRemaining = OlderReaderComparisonBudget)
    {
        var affected = 0;
        var uncheckedCount = 0;
        var samples = new List<string>(3);
        var comparedPairs = new Dictionary<(string First, string Second), bool>();
        foreach (var document in documents)
        {
            if (document.Properties.Count < 2)
            {
                continue;
            }

            // These names fold in the legacy projection or a case-insensitive reader.
            var keys = document.Properties.Keys;
            var collision = FindCollision(keys, StringComparer.OrdinalIgnoreCase);
            if (collision is null && preservesExactNames)
            {
                collision = FindCollision(keys, StringComparer.CurrentCultureIgnoreCase);
                if (collision is null)
                {
                    collision = FindOlderReaderCollision(keys.ToArray(), comparedPairs, ref comparisonsRemaining,
                        out var fullyAssessed);
                    if (!fullyAssessed)
                    {
                        uncheckedCount++;
                    }
                }
            }

            if (collision is null)
            {
                continue;
            }

            affected++;
            if (samples.Count < 3)
            {
                samples.Add($"{document.Name} ({string.Join(" / ", collision)})");
            }
        }

        var losses = new List<FileFormatDataLossItem>(2);
        if (affected > 0)
        {
            losses.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                preservesExactNames ? OlderReaderField : Field, affected, string.Join(", ", samples)));
        }

        if (uncheckedCount > 0)
        {
            losses.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                OlderReaderUncheckedField, uncheckedCount));
        }

        return losses;
    }

    private static IEnumerable<string>? FindCollision(IEnumerable<string> keys, StringComparer comparer) =>
        keys.GroupBy(key => key, comparer).FirstOrDefault(group => group.Skip(1).Any());

    private static string[]? FindOlderReaderCollision(string[] keys,
        Dictionary<(string First, string Second), bool> comparedPairs, ref int comparisonsRemaining,
        out bool fullyAssessed)
    {
        fullyAssessed = true;
        for (var first = 0; first < keys.Length - 1; first++)
        {
            for (var second = first + 1; second < keys.Length; second++)
            {
                if (comparisonsRemaining <= 0)
                {
                    fullyAssessed = false;
                    return null;
                }

                comparisonsRemaining--;
                var pair = (First: keys[first], Second: keys[second]);
                if (!comparedPairs.TryGetValue(pair, out var matches))
                {
                    foreach (var comparer in OlderReaderComparers.Value)
                    {
                        if (comparisonsRemaining <= 0)
                        {
                            fullyAssessed = false;
                            return null;
                        }

                        comparisonsRemaining--;
                        if (comparer.Equals(pair.First, pair.Second))
                        {
                            matches = true;
                            break;
                        }
                    }

                    if (comparedPairs.Count < MaximumCachedPairs)
                    {
                        comparedPairs.Add(pair, matches);
                    }
                }

                if (matches)
                {
                    return [pair.First, pair.Second];
                }
            }
        }

        return null;
    }
}

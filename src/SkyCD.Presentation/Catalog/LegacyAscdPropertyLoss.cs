using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.FileFormats;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

internal static class LegacyAscdPropertyLoss
{
    internal static IReadOnlyList<FileFormatDataLossItem> Assess(
        string formatId, IReadOnlyList<CatalogDocument> documents)
    {
        if (!IsAscd(formatId))
        {
            return [];
        }

        // The SDK assessment gets only stringified custom properties. Use the same typed values
        // projected into the ASCD writer payload to detect entries it can only represent as text.
        return documents.SelectMany(document => document.Properties
                .Where(property => !LegacyAscdPropertyValueCodec.CanPreserveJson(property.Key, Normalize(property.Value, 0)))
                .Select(property => (property.Key, document.Name)))
            .GroupBy(property => property.Key, StringComparer.OrdinalIgnoreCase)
            .Select(properties => new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                FileFormatDataLossFields.PropertyKeyPrefix + properties.Key, properties.Count(),
                string.Join(", ", properties.Select(property => property.Name).Take(3))))
            .ToArray();
    }

    internal static List<Dictionary<string, object?>> PrepareRows(
        string formatId, List<Dictionary<string, object?>> rows)
    {
        if (IsAscd(formatId))
        {
            foreach (var row in rows)
            {
                if (row["properties"] is Dictionary<string, object?> properties)
                {
                    row["properties"] = properties.Where(property =>
                            LegacyAscdPropertyValueCodec.IsJsonPropertyName(property.Key))
                        .ToDictionary(property => property.Key,
                            property => PrepareValue(property.Key, Normalize(property.Value, 0)), properties.Comparer);
                }
            }
        }

        return rows;
    }

    private static object? PrepareValue(string key, object? value)
    {
        if (LegacyAscdPropertyValueCodec.CanPreserveJson(key, value))
        {
            return value;
        }

        return value is JsonElement { ValueKind: not JsonValueKind.Undefined } json
            ? json.GetRawText()
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static bool IsAscd(string formatId) =>
        formatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase);

    private static object? Normalize(object? value, int depth)
    {
        if (depth > LegacyAscdPropertyValueCodec.MaximumDepth)
        {
            return value;
        }

        // Couchbase can leave raw containers inside a property array even after hydration.
        return value switch
        {
            IDictionaryObject dictionary => dictionary.Keys.ToDictionary(key => key,
                key => Normalize(dictionary.GetValue(key), depth + 1), StringComparer.Ordinal),
            ArrayObject array => Enumerable.Range(0, array.Count)
                .Select(index => Normalize(array.GetValue(index), depth + 1)).ToList(),
            IDictionary<string, object?> dictionary => dictionary.ToDictionary(property => property.Key,
                property => Normalize(property.Value, depth + 1), StringComparer.Ordinal),
            Array array when !LegacyAscdPropertyValueCodec.IsSupportedArray(array) => array,
            IList list => list.Cast<object?>().Select(item => Normalize(item, depth + 1)).ToList(),
            _ => value
        };
    }
}

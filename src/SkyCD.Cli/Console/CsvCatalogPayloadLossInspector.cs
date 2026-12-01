using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Cli.Console;

/// <summary>Assesses entry and catalog metadata that a native CSV conversion cannot preserve.</summary>
internal static class CsvCatalogPayloadLossInspector
{
    public static IReadOnlyList<FileFormatDataLossItem> Assess(
        FileFormatManager fileFormatManager,
        string outputFormatId,
        string fileName,
        object payload)
    {
        if (!outputFormatId.Equals("skycd-csv", StringComparison.OrdinalIgnoreCase) ||
            payload is not JsonElement { ValueKind: JsonValueKind.Object } payloadObject ||
            !TryGetProperty(payloadObject, "nodes", out var nodes) ||
            nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var entries = nodes.EnumerateArray()
            .Where(static node => node.ValueKind == JsonValueKind.Object)
            .Select(CreateEntry)
            .ToArray();
        var scopeItems = payloadObject.EnumerateObject()
            .Where(static property => !property.Name.Equals("nodes", StringComparison.OrdinalIgnoreCase))
            .Select(CreateScopeItem)
            .Where(static item => item is not null)
            .Cast<FileFormatDataLossItem>()
            .ToArray();

        return fileFormatManager.AssessDataLoss(outputFormatId, fileName, entries, scopeItems);
    }

    private static FileFormatDataLossEntry CreateEntry(JsonElement row)
    {
        var properties = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (TryGetProperty(row, "properties", out var propertyValues) &&
            propertyValues.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in propertyValues.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Null)
                {
                    properties[property.Name] = property.Value.ToString();
                }
            }
        }

        var sizeText = ReadValue(row, "sizeBytes");
        long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);

        return new FileFormatDataLossEntry(
            ReadValue(row, "nodeId") ?? string.Empty,
            ReadValue(row, "parentId"),
            ReadValue(row, "name") ?? string.Empty,
            ReadValue(row, "kind") ?? string.Empty,
            size,
            ReadValue(row, "status"),
            properties);
    }

    private static FileFormatDataLossItem? CreateScopeItem(JsonProperty property)
    {
        var affectedCount = property.Value.ValueKind switch
        {
            JsonValueKind.Array => property.Value.GetArrayLength(),
            JsonValueKind.Object => property.Value.EnumerateObject().Count(),
            JsonValueKind.Null or JsonValueKind.Undefined => 0,
            JsonValueKind.String when string.IsNullOrWhiteSpace(property.Value.GetString()) => 0,
            _ => 1
        };

        if (affectedCount == 0)
        {
            return null;
        }

        var category = property.Name.Equals("virtualCollections", StringComparison.OrdinalIgnoreCase)
            ? FileFormatDataLossCategories.Collections
            : "catalogMetadata";
        return new FileFormatDataLossItem(category, property.Name, affectedCount);
    }

    private static string? ReadValue(JsonElement row, string propertyName) =>
        TryGetProperty(row, propertyName, out var value) ? value.ToString() : null;

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        if (element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

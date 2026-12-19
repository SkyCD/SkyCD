using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.FileFormats;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Properties.PropertiesCollection;

namespace SkyCD.Core.Catalog;

internal static class CatalogPropertiesProjection
{
    internal const string CatalogMetadataCategory = FileFormatDataLossCategories.CatalogMetadata;

    private static readonly HashSet<string> ReservedSections = new(StringComparer.Ordinal)
    {
        "nodes", "items", "entries", "catalogScope", "importSummary",
        CatalogScopeDataService.TagDefinitionsName
    };

    internal static bool IsReservedSection(string name) => ReservedSections.Contains(name);

    internal static DocumentProperties ExtractFromPayload(object? payload, Action reportPropertyFallback)
    {
        var properties = new DocumentProperties();
        IEnumerable<KeyValuePair<string, JsonElement>> fields = payload switch
        {
            CatalogFileImport import => import.Sections,
            JsonElement { ValueKind: JsonValueKind.Object } json => json.EnumerateObject()
                .Select(property => KeyValuePair.Create(property.Name, property.Value)),
            IReadOnlyDictionary<string, object?> values => values
                .Where(field => field.Value is JsonElement)
                .Select(field => KeyValuePair.Create(field.Key, (JsonElement)field.Value!)),
            _ => []
        };
        foreach (var (key, value) in fields)
        {
            if (ReservedSections.Contains(key))
            {
                continue;
            }

            if (NativeJsonPropertyValue.TryRead(value, out var native))
            {
                properties[key] = native;
            }
            else
            {
                properties[key] = value.GetRawText();
                reportPropertyFallback();
            }
        }

        return properties;
    }

    internal static SdkProperties ReadForAssessment(DocumentProperties source,
        IReadOnlySet<string>? secretNames)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, stored) in source)
        {
            if (InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                secretNames?.Contains(key) == true)
            {
                continue;
            }

            var value = CatalogPropertyProtection.ReadCatalogObjectFields(key, stored);
            if (CatalogPropertyProtection.IsEncrypted(value))
            {
                continue;
            }

            var hasBaseline = source.TryGetOriginalStoredValue(key, out var baseline);
            if (CatalogPropertyModelRegistry.TrySerializeCatalogModel(key, value, hasBaseline, baseline,
                    out var serialized))
            {
                value = serialized;
            }

            properties.Add(key, CatalogRecordProjection.NormalizeStorageContainers(value, 0));
        }

        return new SdkProperties(properties);
    }

    internal static SdkProperties ReadForPlugin(DocumentProperties source,
        IReadOnlySet<string>? secretNames)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, stored) in source)
        {
            if (InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                secretNames?.Contains(key) == true)
            {
                continue;
            }

            var value = CatalogPropertyProtection.ReadCatalogObjectFields(key, stored);
            if (CatalogPropertyProtection.IsEncrypted(value))
            {
                continue;
            }

            if (CatalogPropertyModelRegistry.TryConvertCatalogProperty(key, value, out var converted))
            {
                value = converted;
            }

            properties.Add(key, CatalogRecordProjection.CopyCatalogPropertyValue(value));
        }

        return new SdkProperties(properties);
    }

    internal static SdkProperties ProjectForOutput(DocumentProperties source)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, stored) in source)
        {
            var value = stored;
            var hasBaseline = source.TryGetOriginalStoredValue(key, out var baseline);
            if (CatalogPropertyModelRegistry.TrySerializeCatalogModel(key, value, hasBaseline, baseline,
                    out var serialized))
            {
                value = serialized;
            }

            properties.Add(key, CatalogRecordProjection.NormalizeStorageContainers(value, 0));
        }

        return new SdkProperties(properties);
    }

    internal static SdkProperties ProjectStandaloneForAssessment(DocumentProperties source,
        IReadOnlySet<string>? secretNames)
    {
        var output = ProjectForOutput(source);
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in output)
        {
            properties[key] = InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                secretNames?.Contains(key) == true ||
                CatalogPropertyProtection.IsEncrypted(value)
                ? "•••"
                : CatalogPropertyProtection.ReadPublicCatalogObjectFields(key, value, secretNames);
        }

        return new SdkProperties(properties);
    }

    internal static IReadOnlyList<FileFormatDataLossItem> AddMalformedTypedPropertyLoss(
        IReadOnlyList<FileFormatDataLossItem> items, DocumentProperties? properties)
    {
        if (properties is null || properties.MalformedTypedPropertyKeys.Count == 0)
        {
            return items;
        }

        var assessed = items.Select(item => (item.Category, item.Name)).ToHashSet();
        var result = new List<FileFormatDataLossItem>(items);
        foreach (var key in properties.MalformedTypedPropertyKeys.OrderBy(key => key, StringComparer.Ordinal))
        {
            var name = FileFormatDataLossFields.PropertyKeyPrefix + key;
            if (assessed.Add((CatalogMetadataCategory, name)))
            {
                result.Add(new FileFormatDataLossItem(CatalogMetadataCategory, name, 1));
            }
        }

        return result;
    }
}

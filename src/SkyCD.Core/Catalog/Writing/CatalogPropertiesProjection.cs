using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.FileFormats.DataLoss;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;

namespace SkyCD.Core.Catalog.Writing;

internal static class CatalogPropertiesProjection
{
    private static readonly HashSet<string> ReservedSections = new(StringComparer.Ordinal)
    {
        "nodes", "items", "entries", "catalogScope", "importSummary"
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

            properties.Add(key, CatalogItemProjection.NormalizeStorageContainers(value, 0));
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

            properties.Add(key, CatalogItemProjection.CopyCatalogPropertyValue(value));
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

            properties.Add(key, CatalogItemProjection.NormalizeStorageContainers(value, 0));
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

    internal static FileFormatDataLossCollection AddMalformedTypedPropertyLoss(
        FileFormatDataLossCollection items, DocumentProperties? properties)
    {
        if (properties is not null)
            items.Add(FileFormatDataLossCategories.MalformedCatalogProperties, properties.MalformedTypedPropertyKeys.Count);
        return items;
    }
}

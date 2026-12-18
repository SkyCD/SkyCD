using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using Couchbase.Lite;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Collections;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;

namespace SkyCD.Core.Catalog;

internal static class CatalogRecordProjection
{
    internal const string SourceTypeProperty = KnownPropertyKeys.LiveSourceType;

    internal static ILiveSourceConfigurationModel ReadSourceConfiguration(object? value, Type modelType)
    {
        if (value is ILiveSourceConfigurationModel model && modelType.IsInstanceOfType(model))
        {
            return model;
        }

        var normalized = NormalizeStorageContainers(value, 0);
        var json = normalized is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(normalized ?? new object(), JsonSerializerOptions.Web);
        return json.Deserialize(modelType, JsonSerializerOptions.Web) as ILiveSourceConfigurationModel
            ?? throw new SourceRecordImportException();
    }

    internal static IReadOnlyDictionary<string, object?> ReadSourceConfigurationFields(CatalogDocument document) =>
        ReadSourceConfigurationFields(document.Properties.GetValueOrDefault(KnownPropertyKeys.LiveSourceConfiguration));

    internal static IReadOnlyDictionary<string, object?> ReadSourceConfigurationFields(object? value)
    {
        var normalized = NormalizeStorageContainers(value, 0);
        if (normalized is IReadOnlyDictionary<string, object?> fields)
        {
            return fields;
        }

        var json = normalized is JsonElement element ? element : JsonSerializer.SerializeToElement(normalized, JsonSerializerOptions.Web);
        return NativeJsonPropertyValue.TryRead(json, out var data) && data is IReadOnlyDictionary<string, object?> configuration
            ? configuration : ReadOnlyDictionary<string, object?>.Empty;
    }

    internal static bool IsSourceEnabled(CatalogDocument document) =>
        ReadSourceConfigurationFields(document).GetValueOrDefault("isEnabled") is not false;

    public static CatalogRecord Read(CatalogDocument document, bool readSourceConfiguration = false,
        IReadOnlySet<string>? secretNames = null, bool copyPropertyValues = false,
        bool serializeTypedProperties = false)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, stored) in document.Properties)
        {
            if (InternetSourceRefreshSettings.IsCredentialStorageProperty(key) || secretNames?.Contains(key) == true)
            {
                continue;
            }

            var value = key == KnownPropertyKeys.LiveSourceConfiguration
                ? readSourceConfiguration
                    ? CatalogPropertyProtection.ReadObjectFields(key, stored)
                    : CatalogPropertyProtection.ReadPublicObjectFields(key, stored, secretNames)
                : readSourceConfiguration ? CatalogPropertyProtection.Read(key, stored) : CatalogPropertyProtection.ReadObjectFields(key, stored);
            if (readSourceConfiguration && key == KnownPropertyKeys.LiveSourceConfiguration &&
                CatalogPropertyProtection.ContainsEncryptedField(key, value))
            {
                throw new SourceRecordImportException();
            }
            if (CatalogPropertyProtection.IsEncrypted(value))
            {
                if (readSourceConfiguration)
                {
                    throw new SourceRecordImportException();
                }
                continue;
            }

            if (key != KnownPropertyKeys.LiveSourceConfiguration)
            {
                if (serializeTypedProperties)
                {
                    var hasBaseline = document.Properties.TryGetOriginalStoredValue(key, out var baseline);
                    if (CatalogPropertyModelRegistry.TrySerializeModel(key, value, hasBaseline, baseline,
                        out var serialized))
                    {
                        value = serialized;
                    }
                }
                else if (CatalogPropertyModelRegistry.TryConvertProperty(key, value, out var converted))
                {
                    value = converted;
                }
            }

            properties.Add(key, copyPropertyValues ? CopyPropertyValue(value) : value);
        }

        return Project(document, properties);
    }

    internal static Dictionary<string, object?> SerializeTypedPropertiesForStorage(
        CatalogDocument document, Dictionary<string, object?> properties)
    {
        Dictionary<string, object?>? result = null;
        foreach (var (key, value) in properties)
        {
            if (key == KnownPropertyKeys.LiveSourceConfiguration)
            {
                continue;
            }

            var hasBaseline = document.Properties.TryGetOriginalStoredValue(key, out var baseline);
            if (CatalogPropertyModelRegistry.TrySerializeModel(key, value, hasBaseline, baseline, out var serialized) &&
                !ReferenceEquals(value, serialized))
            {
                result ??= new Dictionary<string, object?>(properties, StringComparer.Ordinal);
                result[key] = serialized;
            }
        }

        return result ?? properties;
    }

    internal static CatalogRecord ReadLiveSourceFolder(CatalogDocument document, Type modelType)
    {
        var folder = Read(document, readSourceConfiguration: true);
        var properties = new Dictionary<string, object?>(folder.Properties, StringComparer.Ordinal)
        {
            [KnownPropertyKeys.LiveSourceConfiguration] = ReadSourceConfiguration(folder.Properties.GetValueOrDefault(KnownPropertyKeys.LiveSourceConfiguration), modelType)
        };
        return folder with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(properties) };
    }

    internal static object? CopyPropertyValue(object? value) => value switch
    {
        JsonElement element => element.Clone(),
        Blob { Content: { } content } blob => new Blob(blob.ContentType ?? "application/octet-stream", content),
        Blob blob => blob,
        byte[] bytes => (byte[])bytes.Clone(),
        null or string or ValueType => value,
        _ when CatalogPropertyModelRegistry.IsRegisteredModelValue(value) => value,
        _ => JsonSerializer.SerializeToElement(value)
    };

    public static CatalogDocument Import(CatalogRecord record, string? originalParentId = null)
    {
        var properties = new PropertiesCollection(record.Properties.ToDictionary(StringComparer.Ordinal));
        if (record.SourceType is not null)
        {
            properties[SourceTypeProperty] = record.SourceType;
        }
        if (properties.GetValueOrDefault(KnownPropertyKeys.LiveSourceConfiguration) is ILiveSourceConfigurationModel)
        {
            properties[KnownPropertyKeys.LiveSourceConfiguration] = ReadSourceConfigurationFields(properties[KnownPropertyKeys.LiveSourceConfiguration]);
        }

        return new CatalogDocument
        {
            Id = record.Id,
            Name = record.Name,
            ParentId = record.ParentId,
            OriginalParentId = originalParentId,
            Size = record.Size,
            Type = (CatalogDocumentType)record.Kind,
            ChildrenCount = record.ChildrenCount,
            ContentsState = (CatalogContentsState)record.ContentsState,
            Status = record.Status,
            UnresolvedAscdStatus = record.UnresolvedStatusName,
            Properties = properties
        };
    }

    internal static CatalogRecord Project(CatalogDocument document, Dictionary<string, object?> properties) =>
        new(document.Id, document.Name, (CatalogRecordKind)document.Type)
        {
            ParentId = document.ParentId,
            Size = document.Size,
            ChildrenCount = document.ChildrenCount,
            ContentsState = (CatalogRecordContentsState)document.ContentsState,
            Status = document.Status,
            UnresolvedStatusName = document.UnresolvedAscdStatus,
            SourceType = document.Properties.GetValueOrDefault(SourceTypeProperty) as string,
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(properties.Select(property => new KeyValuePair<string, object?>(property.Key, NormalizeStorageContainers(property.Value, depth: 0))), properties.Comparer)
        };

    internal static object? NormalizeStorageContainers(object? value, int depth)
    {
        if (depth >= 64)
        {
            return value;
        }

        return value switch
        {
            IDictionaryObject dictionary => dictionary.Keys.ToDictionary(key => key,
                key => NormalizeStorageContainers(dictionary.GetValue(key), depth + 1), StringComparer.Ordinal),
            ArrayObject array => Enumerable.Range(0, array.Count)
                .Select(index => NormalizeStorageContainers(array.GetValue(index), depth + 1)).ToList(),
            IDictionary<string, object?> dictionary => dictionary.ToDictionary(property => property.Key,
                property => NormalizeStorageContainers(property.Value, depth + 1), StringComparer.Ordinal),
            Array array when array.Rank != 1 || array.GetLowerBound(0) != 0 => array,
            IList list => list.Cast<object?>().Select(item => NormalizeStorageContainers(item, depth + 1)).ToList(),
            _ => value
        };
    }
}

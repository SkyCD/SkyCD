using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Collections;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogRecordProjection
{
    internal const string SourceTypeProperty = "skycd.live_source_type";

    public static CatalogRecord Read(CatalogDocument document, bool readSourceConfiguration = false,
        IReadOnlySet<string>? secretNames = null, bool copyPropertyValues = false)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, stored) in document.Properties)
        {
            if (InternetSourceRefreshSettings.IsCredentialStorageProperty(key) || secretNames?.Contains(key) == true)
            {
                continue;
            }

            var value = readSourceConfiguration ? CatalogPropertyProtection.Read(key, stored) : stored;
            if (CatalogPropertyProtection.IsEncrypted(value))
            {
                if (readSourceConfiguration)
                {
                    throw new SourceRecordImportException();
                }
                continue;
            }

            properties.Add(key, copyPropertyValues ? CopyPropertyValue(value) : value);
        }

        return Project(document, properties);
    }

    internal static object? CopyPropertyValue(object? value) => value switch
    {
        JsonElement element => element.Clone(),
        null or string or ValueType => value,
        _ => JsonSerializer.SerializeToElement(value)
    };

    public static CatalogDocument Import(CatalogRecord record)
    {
        var properties = new PropertiesCollection(record.Properties.ToDictionary(StringComparer.Ordinal));
        if (record.SourceType is not null)
        {
            properties[SourceTypeProperty] = record.SourceType;
        }

        return new CatalogDocument
        {
            Id = record.Id,
            Name = record.Name,
            ParentId = record.ParentId,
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
            Properties = new ReadOnlyDictionary<string, object?>(properties)
        };
}

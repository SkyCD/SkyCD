using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Managers;

using SkyCD.SDK.FileFormats.DataLoss;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Core.Catalog.Writing;

internal static class CatalogWritePreparation
{
    internal static List<Dictionary<string, object?>> BuildRows(
        IReadOnlyList<CatalogDocument> documents, bool forExport)
    {
        var rows = CatalogSaveSnapshot.BuildRows(documents);
        if (forExport)
        {
            foreach (var row in rows)
            {
                if (row["properties"] is Dictionary<string, object?> properties &&
                    properties.TryGetValue(KnownPropertyKeys.LastWriteTime, out var modified) && modified is not null)
                {
                    row["modified"] = modified;
                }
            }
        }

        return rows;
    }

    internal static async Task<FileFormatDataLossCollection> AssessAsync(
        FileFormatManager formats, string formatId, string path, IReadOnlyList<CatalogDocument> documents,
        List<Dictionary<string, object?>> rows, FileFormatDataLossCollection lossScopeItems,
        CancellationToken cancellationToken,
        DocumentProperties? catalogProperties = null, IReadOnlySet<string>? secretNames = null)
    {
        var records = documents.Select((document, index) => CatalogItemProjection.Read(document,
            serializeTypedProperties: true) with
        {
            Path = rows[index].GetValueOrDefault("path") as string
        });
        var properties = BuildProperties(catalogProperties is null
            ? null
            : CatalogPropertiesProjection.ReadForAssessment(catalogProperties, secretNames));
        var fileName = Path.GetFileName(path);
        var loss = await formats.AssessDataLossAsync(formatId, fileName,
            new CatalogItemCollection(records, properties, fileName, formatId), lossScopeItems, cancellationToken).ConfigureAwait(false);
        return CatalogPropertiesProjection.AddMalformedTypedPropertyLoss(
            AddMalformedTypedPropertyLoss(loss, documents), catalogProperties);
    }

    internal static FileFormatDataLossCollection TypedPropertyLoss(IEnumerable<CatalogDocument> documents,
        DocumentProperties? catalogProperties = null) =>
        CatalogPropertiesProjection.AddMalformedTypedPropertyLoss(
            AddMalformedTypedPropertyLoss(new FileFormatDataLossCollection(), documents), catalogProperties);

    internal static FileFormatDataLossCollection AddMalformedTypedPropertyLoss(
        FileFormatDataLossCollection items, IEnumerable<CatalogDocument> documents)
    {
        items.Add(FileFormatDataLossCategories.MalformedEntryProperties,
            documents.Sum(document => (long)document.Properties.MalformedTypedPropertyKeys.Count));
        return items;
    }

    internal static SdkProperties BuildProperties(
        IReadOnlyDictionary<string, object?>? catalogProperties = null)
    {
        var properties = catalogProperties is null
            ? new SdkProperties()
            : new SdkProperties(catalogProperties);
        return properties;
    }

    internal static CatalogFileOutput BuildOutput(
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        DocumentProperties? catalogProperties = null)
    {
        var records = documents.Select((document, index) => ProjectOutput(document, rows[index]));
        var properties = BuildProperties(catalogProperties is null
            ? null
            : CatalogPropertiesProjection.ProjectForOutput(catalogProperties));
        return new CatalogFileOutput(records, properties);
    }

    internal static CatalogItem ProjectOutput(CatalogDocument document, Dictionary<string, object?> row)
    {
        var properties = (Dictionary<string, object?>)row["properties"]!;
        properties = CatalogItemProjection.SerializeTypedPropertiesForStorage(document, properties);
        return CatalogItemProjection.Project(document, properties) with
        {
            Path = row.GetValueOrDefault("path") as string,
            ParentId = row["parentId"] as string,
            ChildrenCount = (long)row["childrenCount"]!
        };
    }
}

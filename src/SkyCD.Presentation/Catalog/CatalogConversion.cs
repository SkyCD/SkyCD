using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogConversion(FileFormatManager formats)
{
    internal async Task<(string InputFormatId, string OutputFormatId, IReadOnlyList<FileFormatDataLossItem> Loss)>
        ConvertAsync(string inputPath, string destination, string? inputFormat, string? outputFormat, bool overwrite,
            CancellationToken cancellationToken)
    {
        var destinationFormat = formats.ResolveFormatId(outputFormat, destination, forWrite: true);
        var directory = Directory.CreateTempSubdirectory("skycd-convert-");
        try
        {
            using var databases = new DatabaseManager();
            databases.Connect("default", directory.FullName);
            var repositories = new RepositoryManager(databases);
            CatalogFormatMetadata? sourceMetadata = null;
            var (sourceFormat, unrestoredScope) = await new CatalogLoadService(formats).LoadWithFormatAsync(inputPath,
                (payload, formatId, progress) =>
                {
                    sourceMetadata = CatalogFormatMetadata.Capture(payload, formatId);
                    var scope = CatalogPayloadMetadata.GetUnrestoredScope(payload);
                    if (sourceMetadata.AppliesTo(destinationFormat))
                        scope.RemoveAll(item => item.Category == "catalogMetadata" && sourceMetadata.Contains(item.Name));
                    var propertyFallbacks = 0;
                    CatalogImport.ReplaceContents(repositories, payload, formatId,
                        () => propertyFallbacks++, progress, cancellationToken);
                    if (propertyFallbacks > 0)
                    {
                        scope.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                            "jsonPropertyTypes", propertyFallbacks));
                    }

                    return (formatId, scope);
                }, new Progress<int>(), cancellationToken, inputFormat);

            var documents = repositories.For<CatalogDocument>().GetAll();
            var tags = ((TagDocumentRepository)repositories.For<TagDocument>()).GetOrdered();
            var locations = ((LocationDocumentRepository)repositories.For<LocationDocument>()).GetOrdered();
            var catalogScope = CatalogScopeDataService.Collect([], [], tags, [], locations, []);
            var writer = formats.GetWriterForFormat(destinationFormat, Path.GetFileName(destination));
            var lossScope = CatalogWritePreparation.GetLossScopeItems(writer, catalogScope, tags, locations);
            var preserveExactProperties = CatalogWritePreparation.SupportsExactProperties(formats, destinationFormat, destination);
            var rows = CatalogWritePreparation.BuildRows(documents, preserveExactProperties, forExport: true);
            var loss = await CatalogWritePreparation.AssessAsync(formats, destinationFormat, destination, documents, rows, lossScope,
                CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties), cancellationToken);
            var output = CatalogWritePreparation.BuildOutput(writer, documents, rows,
                tags, locations.Count > 0 ? locations : null);
            var prepared = formats.PrepareRecordsForWrite(destinationFormat, Path.GetFileName(destination),
                output.Records.ToAsyncEnumerable(), cancellationToken);
            await formats.WriteCatalogFileAsync(destinationFormat, destination, prepared,
                sourceMetadata?.Merge(destinationFormat, output.Metadata) ?? output.Metadata, overwrite, cancellationToken: cancellationToken, allowInPlaceFallback: false);

            return (sourceFormat, destinationFormat, [.. unrestoredScope, .. loss]);
        }
        finally
        {
            // Conversion owns this directory. Cleanup failure must not mask conversion or write errors.
            try
            {
                directory.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

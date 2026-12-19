using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Documents.Collections;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Catalog;

internal sealed class CatalogConversion(
    FileFormatManager formats,
    IReadOnlyList<ICatalogImportPluginCapability>? importCapabilities = null)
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
            var (sourceFormat, unrestoredScope) = await new CatalogLoadService(formats).LoadWithFormatAsync(inputPath,
                (payload, formatId, progress) =>
                {
                    var scope = CatalogPayloadMetadata.GetUnrestoredScope(payload);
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
            var imported = documents.Select(document =>
            {
                var record = CatalogItemProjection.Read(document);
                return record with { Path = "/" + document.Name };
            }).ToArray();
            await RunImportCapabilitiesAsync(imported, cancellationToken);

            var tags = ((TagDocumentRepository)repositories.For<TagDocument>()).GetOrdered();
            var catalogScope = CatalogScopeDataService.Collect([], [], tags, []);
            var catalogProperties = ((CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>())
                .ReadProperties();

            var rows = CatalogWritePreparation.BuildRows(documents, forExport: true);
            var loss = await CatalogWritePreparation.AssessAsync(formats, destinationFormat, destination, documents, rows, catalogScope,
                cancellationToken, catalogProperties, tagDefinitions: tags);
            var output = CatalogWritePreparation.BuildOutput(documents, rows, tags, catalogProperties);
            await formats.WriteCatalogFileAsync(destinationFormat, destination,
                new CatalogItemCollection(output.Records, output.Properties),
                overwrite, cancellationToken: cancellationToken, allowInPlaceFallback: false);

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

    private async Task RunImportCapabilitiesAsync(
        IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken)
    {
        if (importCapabilities is null)
        {
            return;
        }

        foreach (var capability in importCapabilities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            try
            {
                var token = linkedCts.Token;
                await Task.Run(() => capability.OnEntriesImportedAsync(entries, token), token)
                    .WaitAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "import", exception);
            }
        }
    }
}

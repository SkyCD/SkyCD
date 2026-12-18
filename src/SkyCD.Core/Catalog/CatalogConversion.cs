using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Core.Catalog;

internal sealed class CatalogConversion(
    FileFormatManager formats,
    IReadOnlyList<ICatalogImportPluginCapability>? importCapabilities = null,
    IReadOnlyList<ICatalogMetadataProvider>? metadataProviders = null)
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
            var catalogId = Guid.NewGuid().ToString("N");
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
            var imported = documents.Select(document =>
            {
                var record = CatalogRecordProjection.Read(document);
                return record with { Path = "/" + document.Name };
            }).ToArray();
            var importedSections = sourceMetadata?.Sections ??
                (IReadOnlyDictionary<string, System.Text.Json.JsonElement>)new Dictionary<string, System.Text.Json.JsonElement>();
            await RunImportCapabilitiesAsync(imported, importedSections, catalogId, cancellationToken);
            var pluginMetadata = CollectCatalogMetadata(catalogId);

            var tags = ((TagDocumentRepository)repositories.For<TagDocument>()).GetOrdered();
            var catalogScope = CatalogScopeDataService.Collect([], [], tags, []);
            if (pluginMetadata is not null)
            {
                unrestoredScope.RemoveAll(item => item.Category == "catalogMetadata" &&
                    pluginMetadata.ContainsKey(item.Name));
            }

            var rows = CatalogWritePreparation.BuildRows(documents, forExport: true);
            var loss = await CatalogWritePreparation.AssessAsync(formats, destinationFormat, destination, documents, rows, catalogScope,
                cancellationToken);
            var output = CatalogWritePreparation.BuildOutput(documents, rows, tags, pluginMetadata);
            await formats.WriteCatalogFileAsync(destinationFormat, destination, new CatalogRecordCollection(output.Records),
                sourceMetadata?.Merge(destinationFormat, output.Metadata) ?? output.Metadata,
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
        IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> metadata,
        string catalogId,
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
                await Task.Run(() => capability.OnCatalogImportedAsync(entries, metadata, catalogId, token), token)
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

    private IReadOnlyDictionary<string, object?>? CollectCatalogMetadata(string catalogId)
    {
        if (metadataProviders is null)
        {
            return null;
        }

        Dictionary<string, object?>? metadata = null;
        foreach (var provider in metadataProviders)
        {
            try
            {
                foreach (var pair in provider.GetCatalogMetadata(catalogId))
                {
                    metadata ??= new Dictionary<string, object?>(StringComparer.Ordinal);
                    metadata[pair.Key] = pair.Value;
                }
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.GetType(), "catalog-metadata", exception);
            }
        }

        return metadata;
    }
}

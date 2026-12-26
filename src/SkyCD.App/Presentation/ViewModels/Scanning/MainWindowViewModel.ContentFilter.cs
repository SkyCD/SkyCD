using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Operations;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private ContentFilterExtensionManager? contentFilterExtensionManager;

    /// <summary>
    /// Rebinds the content filters after plugins are discovered or reloaded.
    /// When no filter is enabled, imports proceed without a filtering pass.
    /// </summary>
    public void RefreshContentFilterServices(ContentFilterExtensionManager updatedManager)
    {
        contentFilterExtensionManager = updatedManager ?? throw new ArgumentNullException(nameof(updatedManager));
    }

    /// <summary>
    /// Asks enabled filters about each newly added file and skips excluded files
    /// before metadata staging.
    /// </summary>
    private async Task<IReadOnlyList<CatalogDocument>> ApplyContentFiltersAsync(
        IReadOnlyList<CatalogDocument> documents,
        IOperationProgress? progress,
        CancellationToken cancellationToken)
    {
        var manager = contentFilterExtensionManager;
        if (manager is null || manager.Capabilities.Count == 0)
        {
            return documents;
        }

        var kept = new List<CatalogDocument>(documents.Count);
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.Type != CatalogDocumentType.File)
            {
                kept.Add(document);
                continue;
            }

            var fullPath = GetStringProperty(document, KnownPropertyKeys.FullName);
            var mimeType = MediaMimeType.Normalize(GetStringProperty(document, KnownPropertyKeys.MimeType))
                ?? MediaTypeNames.Application.Octet;
            bool exclude;
            try
            {
                exclude = await manager.ShouldExcludeAsync(
                    document.Name, fullPath, document.Size, mimeType,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // The manager already isolates filter failures; never lose a file here either.
                kept.Add(document);
                continue;
            }

            if (exclude)
            {
                progress?.ReportSkipped(
                    fullPath ?? document.Name,
                    "Excluded by a content filter.",
                    "content-filter");
                continue;
            }

            kept.Add(document);
        }

        return kept;
    }

    private static string? GetStringProperty(CatalogDocument document, string key) =>
        document.Properties.TryGetValue(key, out var value) ? value as string : null;
}

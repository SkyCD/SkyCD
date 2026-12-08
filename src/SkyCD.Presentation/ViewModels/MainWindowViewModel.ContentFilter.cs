using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.ContentFiltering;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Operations;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private ContentFilterExtensionManager? contentFilterExtensionManager;

    /// <summary>
    /// Rebinds the AI content filter capability after plugins are discovered or reloaded.
    /// An empty prompt or a missing backend keeps the import funnel a no-op.
    /// </summary>
    public void RefreshContentFilterServices(ContentFilterExtensionManager updatedManager)
    {
        contentFilterExtensionManager = updatedManager ?? throw new ArgumentNullException(nameof(updatedManager));
    }

    /// <summary>
    /// Extra exclusion pass over freshly added documents: every file is evaluated against the
    /// configured AI filter prompt and dropped before metadata staging when the verdict excludes it.
    /// </summary>
    private async Task<IReadOnlyList<CatalogDocument>> ApplyAiContentFilterAsync(
        IReadOnlyList<CatalogDocument> documents,
        IOperationProgress? progress,
        CancellationToken cancellationToken)
    {
        var manager = contentFilterExtensionManager;
        if (manager is null || !manager.HasConfiguredFilters)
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

            var fullPath = GetStringProperty(document, "FullName");
            var mimeType = GetStringProperty(document, MediaMimeType.PropertyKey);
            AiContentFilterResult verdict;
            try
            {
                verdict = await manager.ShouldExcludeAsync(
                    new AiContentFilterQuery(document.Name, fullPath, document.Size, mimeType, string.Empty, string.Empty),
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

            if (verdict is not null && verdict.IsExcluded)
            {
                progress?.ReportSkipped(
                    fullPath ?? document.Name,
                    verdict.Reason ?? "Excluded by the AI content filter.",
                    "ai-content-filter");
                continue;
            }

            kept.Add(document);
        }

        return kept;
    }

    private static string? GetStringProperty(CatalogDocument document, string key) =>
        document.Properties.TryGetValue(key, out var value) ? value as string : null;
}

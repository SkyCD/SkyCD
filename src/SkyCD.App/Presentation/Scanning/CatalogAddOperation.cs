using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Logging;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Scanning;

internal sealed class CatalogAddOperation(MainWindowViewModel catalog, AddingProgressDialogViewModel progress,
    Func<bool> canAddToTarget)
{
    internal IReadOnlyList<ScanIssue> ScanIssues { get; private set; } = [];

    internal async Task<bool> RunAsync(Func<CancellationToken, Task> addSource)
    {
        try
        {
            var token = progress.CancellationToken;
            CheckTarget(token);
            await addSource(token);

            // Publication has committed. A late cancellation must not interrupt completion.
            progress.CanCancel = false;
            catalog.StatusText = LocalizationService.Current.Get(TextKeys.Done);
            progress.ReportFinished();
            return true;
        }
        catch (OperationCanceledException)
        {
            catalog.StatusText = LocalizationService.Current.Get(TextKeys.ScanCanceled);
            progress.ReportInfo(catalog.StatusText);
            return false;
        }
        catch (Exception exception)
        {
            catalog.StatusText = DiagnosticSecretMasker.Sanitize(PresentationExceptionText.Describe(exception));
            progress.ReportError(catalog.StatusText, exception);
            return false;
        }
    }

    internal async Task ScanAndImportAsync(Func<AddingProgressDialogViewModel, CancellationToken, CatalogScanResult> scan,
        ScanTraversalOptions traversal, AppOptionsDocument options, CancellationToken token)
    {
        var result = await Task.Run(() => scan(progress, token), token);
        ScanIssues = progress.GetScanIssues();
        token.ThrowIfCancellationRequested();
        progress.ReportScanStatistics(result.Statistics);
        PreparePublication(token, overallPercentage: 60);

        progress.ReportStage("Importing documents...", stagePercentage: null, overallPercentage: 80);
        progress.ReportInfo($"Importing {result.Documents.Count} catalog documents into library.");
        await catalog.AddImportedDocumentsAsync(result.Documents, token, progress, traversal, options.IncludeMetadata);
        progress.CanCancel = false;

        if (options.SaveScanErrorsToComments)
        {
            catalog.ApplyScanIssuesToComments(progress.GetScanIssues());
        }
    }

    internal Task PublishLiveSourceAsync(Func<CancellationToken, Task> createSource, CancellationToken token)
    {
        PreparePublication(token, overallPercentage: null);
        return createSource(token);
    }

    private void PreparePublication(CancellationToken token, double? overallPercentage)
    {
        CheckTarget(token);
        var stage = LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications);
        progress.ReportStage(stage, stagePercentage: null, overallPercentage: overallPercentage);
        progress.ReportInfo(stage);
    }

    private void CheckTarget(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!canAddToTarget())
        {
            throw new OperationCanceledException();
        }
    }
}

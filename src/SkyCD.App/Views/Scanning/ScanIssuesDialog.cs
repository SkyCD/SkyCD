using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

/// <summary>Lists the warnings and errors collected during a catalog scan.</summary>
internal static class ScanIssuesDialog
{
    internal static DiagnosticDialogWindow Create(IReadOnlyList<ScanIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);

        var localization = LocalizationService.Current;
        var title = localization.Get(AppUiKeys.ScanIssues);
        var rows = issues.Select(DescribeIssue).ToArray();
        var details = new DiagnosticDetailsView(title, rows, selectRows: true);
        var ok = new Button
        {
            Content = localization.Get(UiKeys.Ok),
            IsDefault = true,
            IsCancel = true
        };
        var saveLabel = localization.Get(AppUiKeys.ScanIssuesSaveAsText);
        var save = new Button { Content = saveLabel };
        var dialog = new DiagnosticDialogWindow(title, title, localization.Get(AppUiKeys.ScanIssuesIntro),
            details, save, ok);
        ok.Click += (_, _) => dialog.Close();

        dialog.ConfigureSave(save, () => (new FilePickerSaveOptions
        {
            Title = saveLabel,
            SuggestedFileName = "scan-issues.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(saveLabel) { Patterns = ["*.txt"] }]
        }, WriteReportAsync), localization.Get(AppUiKeys.ScanIssuesSaved),
            localization.Get(AppUiKeys.ScanIssuesSaveFailed));

        return dialog;

        async Task WriteReportAsync(Stream stream)
        {
            await using var writer = new StreamWriter(stream, leaveOpen: true);
            foreach (var row in rows)
            {
                await writer.WriteLineAsync($"[{row.Label}] {row.Value}");
            }
        }
    }

    private static DiagnosticDetail DescribeIssue(ScanIssue issue)
    {
        var localization = LocalizationService.Current;
        var severity = localization.Get(issue.Severity == ScanIssueSeverity.Warning
            ? AppUiKeys.ScanIssueWarning
            : AppUiKeys.ScanIssueError);
        var message = string.IsNullOrWhiteSpace(issue.ItemPath)
            ? issue.Message
            : $"{issue.ItemPath} — {issue.Message}";
        return new DiagnosticDetail(severity, message);
    }
}

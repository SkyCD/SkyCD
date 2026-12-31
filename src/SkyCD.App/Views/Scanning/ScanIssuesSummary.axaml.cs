using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Controls.Diagnostics;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

/// <summary>Shows the warnings and errors collected during a catalog scan.</summary>
internal sealed partial class ScanIssuesSummary : UserControl
{
    internal ScanIssuesSummary(AddingProgressWindow owner, IReadOnlyList<ScanIssue> issues)
    {
        InitializeComponent();
        var localization = LocalizationService.Current;
        var rows = issues.Select(DescribeIssue).ToArray();
        Details.Content = new DiagnosticDetailsView(localization.Get(AppUiKeys.ScanIssues), rows, selectRows: true);

        var saveLabel = localization.Get(AppUiKeys.ScanIssuesSaveAsText);
        SaveReport.Content = saveLabel;
        DiagnosticFileSave.Configure(owner, SaveReport, () => (new FilePickerSaveOptions
        {
            Title = saveLabel,
            SuggestedFileName = "scan-issues.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(saveLabel) { Patterns = ["*.txt"] }]
        }, WriteReportAsync), localization.Get(AppUiKeys.ScanIssuesSaved),
            localization.Get(AppUiKeys.ScanIssuesSaveFailed), message => Feedback.Text = message);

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

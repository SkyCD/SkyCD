using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

/// <summary>Exports the warnings and errors collected during a catalog scan.</summary>
internal static class ScanIssueExport
{
    internal static void Configure(Window owner, Button button, IReadOnlyList<ScanIssue> issues,
        Action<string> showFeedback)
    {
        var localization = LocalizationService.Current;
        var lines = issues.Select(FormatIssue).ToArray();
        var saveLabel = localization.Get(AppUiKeys.ScanIssuesSaveAsText);
        var options = new FilePickerSaveOptions
        {
            Title = saveLabel,
            SuggestedFileName = "scan-issues.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(saveLabel) { Patterns = ["*.txt"] }]
        };
        button.Command = new AsyncRelayCommand(() => DiagnosticFileSave.SaveAsync(owner, options,
            WriteReportAsync, localization.Get(AppUiKeys.ScanIssuesSaved),
            localization.Get(AppUiKeys.ScanIssuesSaveFailed), showFeedback));

        async Task WriteReportAsync(Stream stream)
        {
            await using var writer = new StreamWriter(stream, leaveOpen: true);
            foreach (var line in lines)
            {
                await writer.WriteLineAsync(line);
            }
        }
    }

    private static string FormatIssue(ScanIssue issue)
    {
        var localization = LocalizationService.Current;
        var severity = localization.Get(issue.Severity == ScanIssueSeverity.Warning
            ? AppUiKeys.ScanIssueWarning
            : AppUiKeys.ScanIssueError);
        var message = string.IsNullOrWhiteSpace(issue.ItemPath)
            ? issue.Message
            : $"{issue.ItemPath} — {issue.Message}";
        return $"[{severity}] {message}";
    }
}

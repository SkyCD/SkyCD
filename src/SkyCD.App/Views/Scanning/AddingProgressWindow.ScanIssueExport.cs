using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class AddingProgressWindow
{
    private void ConfigureScanIssueExport(IReadOnlyList<ScanIssue> issues)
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
        SaveScanIssues.Command = new AsyncRelayCommand(() => SaveScanIssuesAsync(options, lines));
    }

    private async Task SaveScanIssuesAsync(FilePickerSaveOptions options, IReadOnlyList<string> lines)
    {
        var localization = LocalizationService.Current;
        try
        {
            using (var file = await ModalStoragePicker.SaveFileAsync(this, options))
            {
                if (file is null)
                {
                    return;
                }

                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await using var writer = new StreamWriter(stream, leaveOpen: true);
                foreach (var line in lines)
                {
                    await writer.WriteLineAsync(line);
                }
            }

            ExportFeedback.Text = localization.Get(AppUiKeys.ScanIssuesSaved);
        }
        catch (Exception)
        {
            ExportFeedback.Text = localization.Get(AppUiKeys.ScanIssuesSaveFailed);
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

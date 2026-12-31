using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        var lines = issues.Select(FormatIssue).ToArray();
        var list = new ListBox
        {
            ItemsSource = lines,
            SelectionMode = SelectionMode.Multiple
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(list, title);
        var ok = new Button
        {
            Content = localization.Get(UiKeys.Ok),
            IsDefault = true,
            IsCancel = true
        };
        var saveLabel = localization.Get(AppUiKeys.ScanIssuesSaveAsText);
        var save = new Button { Content = saveLabel };
        var dialog = new DiagnosticDialogWindow(title, title, localization.Get(AppUiKeys.ScanIssuesIntro),
            list, save, ok);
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
        return string.IsNullOrWhiteSpace(issue.ItemPath)
            ? $"[{severity}] {issue.Message}"
            : $"[{severity}] {issue.ItemPath} — {issue.Message}";
    }
}

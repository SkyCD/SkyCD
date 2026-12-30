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
public sealed class ScanIssuesWindow : Window
{
    public ScanIssuesWindow(IReadOnlyList<ScanIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);

        var localization = LocalizationService.Current;
        Title = localization.Get(AppUiKeys.ScanIssues);
        Width = 720;
        Height = 480;
        MinWidth = 560;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var lines = issues.Select(FormatIssue).ToArray();
        var list = new ListBox
        {
            ItemsSource = lines,
            SelectionMode = SelectionMode.Multiple
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(list, Title);
        var ok = new Button
        {
            Content = localization.Get(UiKeys.Ok),
            IsDefault = true,
            IsCancel = true
        };
        ok.Click += (_, _) => Close();
        var saveLabel = localization.Get(AppUiKeys.ScanIssuesSaveAsText);
        var save = new Button { Content = saveLabel };
        var dialog = new DiagnosticDialogContent(Title, localization.Get(AppUiKeys.ScanIssuesIntro), list, save, ok);
        Content = dialog;

        dialog.ConfigureSave(save, () => (new FilePickerSaveOptions
        {
            Title = saveLabel,
            SuggestedFileName = "scan-issues.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(saveLabel) { Patterns = ["*.txt"] }]
        }, WriteReportAsync), localization.Get(AppUiKeys.ScanIssuesSaved),
            localization.Get(AppUiKeys.ScanIssuesSaveFailed));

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

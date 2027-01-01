using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using SkyCD.Core.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Controls.Diagnostics;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

/// <summary>Explicit review and consent before opening the public report submission form.</summary>
internal static class PluginErrorDialog
{
    private static readonly Uri ReportRepository = new("https://github.com/SkyCD/SkyCD");

    internal static DiagnosticDialog Create(PluginFailure failure, bool duringStartup) =>
        Create(failure, duringStartup, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Diagnostics"));

    internal static DiagnosticDialog Create(PluginFailure failure, bool duringStartup, string diagnosticsDirectory)
    {
        var localization = LocalizationService.Current;
        var rows = new ObservableCollection<DiagnosticDetail>();
        var preview = new DiagnosticDetailsView(localization.Get(AppUiKeys.PluginReportTitle), rows);
        var message = localization.FindPluginFailureTranslation(failure)
            ?? "The plugin could not complete the operation.";
        if (duringStartup)
        {
            message = localization.Format(AppUiKeys.PluginStartupFailure, failure.PluginId,
                failure.Operation == "media-settings" ? failure.Reason ?? message : message);
        }

        Func<string>? getIssueBody = null;
        FilePickerSaveOptions? pickerOptions = null;
        Func<Task<ReadOnlyMemory<byte>>>? getReportAsync = null;
        string? feedback = null;

        try
        {
            var report = PluginErrorReport.Create(failure, diagnosticsDirectory);
            AddField(AppUiKeys.PluginReportName, failure.PluginName);
            AddField(AppUiKeys.PluginVersionLabel, failure.PluginVersion);
            AddField(AppUiKeys.PluginReportOperation, failure.Operation);
            AddField(AppUiKeys.PluginReportErrorType, failure.ExceptionType);
            AddField(AppUiKeys.PluginReportHostVersion, report.HostVersion);
            AddField(AppUiKeys.PluginReportId, report.ReportId.ToString());
            AddField(AppUiKeys.PluginReportInstallationId, report.InstallationId.ToString());
            AddField(AppUiKeys.PluginIdentityLabel, failure.PluginId);
            AddField(AppUiKeys.PluginReportIdentityHash, failure.PluginIdentity);
            AddField(AppUiKeys.PluginReportFingerprint, failure.Fingerprint);
            AddField(AppUiKeys.PluginReportFormatVersion, report.SchemaVersion.ToString());
            pickerOptions = new FilePickerSaveOptions
            {
                Title = "Save safe plugin diagnostics",
                SuggestedFileName = $"skycd-report-{report.ReportId}.zip",
                DefaultExtension = "zip"
            };
            getIssueBody = () => report.ToIssueBody();
            getReportAsync = () => CreatePackageAsync(report);
        }
        catch (Exception)
        {
            feedback = "Could not prepare diagnostics. Close this dialog and try again later.";
        }

        var dialog = new DiagnosticDialog(
            title: "A plugin stopped working",
            heading: message,
            introduction: "Review the complete report below. Nothing is sent automatically. GitHub reports are public; submit only after reviewing.",
            details: preview,
            repositoryUrl: getIssueBody is null ? null : ReportRepository,
            issueTitle: $"Plugin failure {failure.Fingerprint}",
            getIssueBody: getIssueBody,
            pickerOptions: pickerOptions,
            getReportAsync: getReportAsync,
            reviewText: "Open GitHub issue form…",
            saveText: "Save diagnostics ZIP…",
            closeText: "Don't send",
            launchFailedText: "Could not open your browser. Save the diagnostics package instead.",
            saveFailedText: "Could not save diagnostics. You can retry or close this dialog.");
        if (feedback is not null)
        {
            dialog.ShowFeedback(feedback);
        }

        return dialog;

        void AddField(string key, string value) => rows.Add(new DiagnosticDetail(localization.Get(key), value));
    }

    private static async Task<ReadOnlyMemory<byte>> CreatePackageAsync(PluginErrorReport report)
    {
        using var buffer = new MemoryStream();
        await report.WritePackageAsync(buffer);
        return buffer.ToArray();
    }
}

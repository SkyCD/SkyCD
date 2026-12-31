using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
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
    internal static DiagnosticDialog Create(PluginFailure failure, bool duringStartup) =>
        Create(failure, duringStartup, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Diagnostics"),
            url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));

    internal static DiagnosticDialog Create(PluginFailure failure, bool duringStartup, string diagnosticsDirectory,
        Action<string> openUrl)
    {
        var localization = LocalizationService.Current;
        var rows = new ObservableCollection<DiagnosticDetail>();
        var preview = new DiagnosticDetailsView(localization.Get(AppUiKeys.PluginReportTitle), rows);
        var follow = new CheckBox { Content = "Include interest in future fixes (optional)" };
        var send = new Button { Content = "Review on GitHub…", IsEnabled = false };
        var save = new Button { Content = "Save diagnostics ZIP…", IsEnabled = false };
        var fixes = new Button { Content = "Find linked fixes", IsEnabled = false };
        var close = new Button { Content = "Don't send", IsCancel = true };
        var message = localization.FindPluginFailureTranslation(failure)
            ?? "The plugin could not complete the operation.";
        if (duringStartup)
        {
            message = localization.Format(AppUiKeys.PluginStartupFailure, failure.PluginId,
                failure.Operation == "media-settings" ? failure.Reason ?? message : message);
        }

        var details = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { preview, follow } };
        Grid.SetRow(follow, 1);
        details[!Grid.RowSpacingProperty] = new DynamicResourceExtension("SkySpaceSm");
        var dialog = new DiagnosticDialog("A plugin stopped working", message,
            "Review the complete report below. Nothing is sent automatically. GitHub reports are public; submit only after reviewing. Subscribe to the resulting issue on GitHub for fix notifications.",
            details, send, save, fixes, close);
        close.Click += (_, _) => dialog.Close();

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
            AddField(AppUiKeys.PluginReportFollowFixes, FollowFixesText(report.FollowFixes));
            var followFixesRow = rows.Count - 1;
            follow.IsCheckedChanged += (_, _) =>
            {
                report = report with { FollowFixes = follow.IsChecked == true };
                rows[followFixesRow] = rows[followFixesRow] with { Value = FollowFixesText(report.FollowFixes) };
            };
            send.IsEnabled = save.IsEnabled = fixes.IsEnabled = true;
            send.Click += (_, _) => Open(report.ReviewUrl);
            fixes.Click += (_, _) => Open(report.FixesUrl);
            DiagnosticFileSave.Configure(dialog, save, () => (new FilePickerSaveOptions
            {
                Title = "Save safe plugin diagnostics",
                SuggestedFileName = $"skycd-report-{report.ReportId}.zip",
                DefaultExtension = "zip"
            }, report.WritePackageAsync), "Diagnostics saved.",
                "Could not save diagnostics. You can retry or close this dialog.", dialog.ShowFeedback);
        }
        catch (Exception)
        {
            dialog.ShowFeedback("Could not prepare diagnostics. Close this dialog and try again later.");
        }

        return dialog;

        void AddField(string key, string value) => rows.Add(new DiagnosticDetail(localization.Get(key), value));

        string FollowFixesText(bool value) => localization.Get(value ? UiKeys.Yes : UiKeys.No);

        void Open(string url)
        {
            try
            {
                openUrl(url);
            }
            catch (Exception)
            {
                dialog.ShowFeedback("Could not open your browser. Save the diagnostics package instead.");
            }
        }
    }
}

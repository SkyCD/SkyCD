using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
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
        var actions = new DiagnosticDialogActions(CloseText: "Don't send");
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
            AddField(AppUiKeys.PluginReportFollowFixes, FollowFixesText(report.FollowFixes));
            var followFixesRow = rows.Count - 1;
            follow.IsCheckedChanged += (_, _) =>
            {
                report = report with { FollowFixes = follow.IsChecked == true };
                rows[followFixesRow] = rows[followFixesRow] with { Value = FollowFixesText(report.FollowFixes) };
            };
            actions = actions with
            {
                Review = new("Review on GitHub…",
                    new RelayCommand<DiagnosticDialog>(dialog => Open(dialog!, report.ReviewUrl))),
                Save = new("Save diagnostics ZIP…",
                    new AsyncRelayCommand<DiagnosticDialog>(dialog => SaveReportAsync(dialog!, report))),
                FindRelated = new("Find linked fixes",
                    new RelayCommand<DiagnosticDialog>(dialog => Open(dialog!, report.FixesUrl)))
            };
        }
        catch (Exception)
        {
            follow.IsEnabled = false;
            feedback = "Could not prepare diagnostics. Close this dialog and try again later.";
        }

        var dialog = new DiagnosticDialog("A plugin stopped working", message,
            "Review the complete report below. Nothing is sent automatically. GitHub reports are public; submit only after reviewing. Subscribe to the resulting issue on GitHub for fix notifications.",
            details, actions);
        if (feedback is not null)
        {
            dialog.ShowFeedback(feedback);
        }

        return dialog;

        void AddField(string key, string value) => rows.Add(new DiagnosticDetail(localization.Get(key), value));

        string FollowFixesText(bool value) => localization.Get(value ? UiKeys.Yes : UiKeys.No);

        void Open(DiagnosticDialog owner, string url)
        {
            try
            {
                openUrl(url);
            }
            catch (Exception)
            {
                owner.ShowFeedback("Could not open your browser. Save the diagnostics package instead.");
            }
        }
    }

    private static Task SaveReportAsync(DiagnosticDialog owner, PluginErrorReport report) =>
        DiagnosticFileSave.SaveAsync(owner, new FilePickerSaveOptions
        {
            Title = "Save safe plugin diagnostics",
            SuggestedFileName = $"skycd-report-{report.ReportId}.zip",
            DefaultExtension = "zip"
        }, report.WritePackageAsync, "Diagnostics saved.",
            "Could not save diagnostics. You can retry or close this dialog.", owner.ShowFeedback);
}

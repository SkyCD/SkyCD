using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Platform.Storage;
using SkyCD.Core.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

/// <summary>Explicit review and consent before opening the public report submission form.</summary>
public sealed class PluginErrorWindow : Window
{
    public PluginErrorWindow(PluginFailure failure, bool duringStartup = false)
        : this(failure, duringStartup, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Diagnostics"),
            url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }))
    {
    }

    internal PluginErrorWindow(PluginFailure failure, bool duringStartup, string diagnosticsDirectory,
        Action<string> openUrl)
    {
        Title = "A plugin stopped working";
        Width = 720;
        Height = 580;
        MinWidth = 560;
        MinHeight = 460;
        var preview = new TextBox { IsReadOnly = true, AcceptsReturn = true };
        ScrollViewer.SetHorizontalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(preview, "Plugin diagnostics report");
        var follow = new CheckBox { Content = "Include interest in future fixes (optional)" };
        var send = new Button { Content = "Review on GitHub…", IsEnabled = false };
        var save = new Button { Content = "Save diagnostics ZIP…", IsEnabled = false };
        var fixes = new Button { Content = "Find linked fixes", IsEnabled = false };
        var close = new Button { Content = "Don't send", IsCancel = true };
        close.Click += (_, _) => Close();
        var message = LocalizationService.Current.FindPluginFailureTranslation(failure)
            ?? "The plugin could not complete the operation.";
        if (duringStartup)
        {
            message = LocalizationService.Current.Format(AppUiKeys.PluginStartupFailure, failure.PluginId,
                failure.Operation == "media-settings" ? failure.Reason ?? message : message);
        }

        var details = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { preview, follow } };
        Grid.SetRow(follow, 1);
        details[!Grid.RowSpacingProperty] = new DynamicResourceExtension("SkySpaceSm");
        var dialog = new DiagnosticDialogContent(message,
            "Review the complete report below. Nothing is sent automatically. GitHub reports are public; submit only after reviewing. Subscribe to the resulting issue on GitHub for fix notifications.",
            details, send, save, fixes, close);
        Content = dialog;

        try
        {
            var report = PluginErrorReport.Create(failure, diagnosticsDirectory);
            preview.Text = report.ToJson();
            follow.IsCheckedChanged += (_, _) =>
            {
                report = report with { FollowFixes = follow.IsChecked == true };
                preview.Text = report.ToJson();
            };
            send.IsEnabled = save.IsEnabled = fixes.IsEnabled = true;
            send.Click += (_, _) => Open(report.ReviewUrl);
            fixes.Click += (_, _) => Open(report.FixesUrl);
            dialog.ConfigureSave(save, () => (new FilePickerSaveOptions
            {
                Title = "Save safe plugin diagnostics",
                SuggestedFileName = $"skycd-report-{report.ReportId}.zip",
                DefaultExtension = "zip"
            }, report.WritePackageAsync), "Diagnostics saved.",
                "Could not save diagnostics. You can retry or close this dialog.");
        }
        catch (Exception)
        {
            dialog.ShowFeedback("Could not prepare diagnostics. Close this dialog and try again later.");
        }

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

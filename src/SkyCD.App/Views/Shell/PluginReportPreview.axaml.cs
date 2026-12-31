using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

internal sealed partial class PluginReportPreview : UserControl
{
    private SelectableTextBlock? followFixesValue;

    internal PluginReportPreview()
    {
        InitializeComponent();
        AutomationProperties.SetName(ReportScroll, LocalizationService.Current.Get(AppUiKeys.PluginReportTitle));
    }

    internal void ShowReport(PluginErrorReport report)
    {
        var failure = report.Failure;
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
        followFixesValue = AddField(AppUiKeys.PluginReportFollowFixes, string.Empty);
        ShowFollowFixes(report.FollowFixes);
    }

    internal void ShowFollowFixes(bool followFixes)
    {
        if (followFixesValue is not null)
        {
            followFixesValue.Text = LocalizationService.Current.Get(followFixes ? UiKeys.Yes : UiKeys.No);
        }
    }

    private SelectableTextBlock AddField(string labelKey, string text)
    {
        var row = Fields.RowDefinitions.Count;
        Fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = new TextBlock
        {
            Text = LocalizationService.Current.Get(labelKey),
            FontWeight = FontWeight.SemiBold
        };
        var value = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLabeledBy(value, label);
        Grid.SetRow(label, row);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        Fields.Children.Add(label);
        Fields.Children.Add(value);
        return value;
    }
}

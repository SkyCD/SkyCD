using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Plugins;

namespace SkyCD.App;

/// <summary>The plugin issue report contains allowlisted diagnostic metadata.</summary>
public sealed record PluginErrorReport(int SchemaVersion, Guid ReportId, Guid InstallationId,
    PluginFailure Failure, string HostVersion)
{
    public static PluginErrorReport Create(PluginFailure failure, string directory)
    {
        Directory.CreateDirectory(directory);
        var identityPath = Path.Combine(directory, "installation-id");
        Guid installationId;
        try
        {
            using var stream = new FileStream(identityPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            installationId = Guid.NewGuid();
            using var writer = new StreamWriter(stream);
            writer.Write(installationId.ToString("D"));
        }
        catch (IOException) when (File.Exists(identityPath))
        {
            installationId = Guid.Parse(File.ReadAllText(identityPath));
        }

        return new PluginErrorReport(1, Guid.NewGuid(), installationId, failure,
            typeof(PluginErrorReport).Assembly.GetName().Version?.ToString() ?? "0.0");
    }

    internal IReadOnlyList<KeyValuePair<string, string>> GetDisplayFields(Func<string, string> localize) =>
    [
        new(localize(AppUiKeys.PluginReportName), Failure.PluginName),
        new(localize(AppUiKeys.PluginVersionLabel), Failure.PluginVersion),
        new(localize(AppUiKeys.PluginReportOperation), Failure.Operation),
        new(localize(AppUiKeys.PluginReportErrorType), Failure.ExceptionType),
        new(localize(AppUiKeys.PluginReportHostVersion), HostVersion),
        new(localize(AppUiKeys.PluginReportId), ReportId.ToString()),
        new(localize(AppUiKeys.PluginReportInstallationId), InstallationId.ToString()),
        new(localize(AppUiKeys.PluginIdentityLabel), Failure.PluginId),
        new(localize(AppUiKeys.PluginReportIdentityHash), Failure.PluginIdentity),
        new(localize(AppUiKeys.PluginReportFingerprint), Failure.Fingerprint),
        new(localize(AppUiKeys.PluginReportFormatVersion), SchemaVersion.ToString()),
    ];

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    internal string ToIssueBody() =>
        "Reviewed diagnostics (please avoid adding private information):\n```json\n" + ToJson() + "\n```";
}

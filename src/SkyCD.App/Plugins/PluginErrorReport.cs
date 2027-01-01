using System;
using System.IO;
using System.Text.Json;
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

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    internal string ToIssueBody() =>
        "Reviewed diagnostics (please avoid adding private information):\n```json\n" + ToJson() + "\n```";
}

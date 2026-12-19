using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Identifies named configuration files whose extension alone cannot describe their format.</summary>
internal sealed class ConfigFileMimeTypeGatherer : IMetadataGatherer
{
    public const int Priority = int.MaxValue;

    public string SourceId => string.Empty;
    public string DisplayName => "Configuration file MIME type";
    public int GatheringPriority => Priority;

    public bool IsSupported(MetadataGatheringInput input) =>
        !string.IsNullOrWhiteSpace(input.FileName) || !string.IsNullOrWhiteSpace(input.Path);

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Success(SourceId));

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var detected = string.IsNullOrWhiteSpace(input.Path)
            ? Detect(input.FileName)
            : Detect(input.Path);
        if (detected is not null)
            properties[KnownPropertyKeys.MimeType] = detected;
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }

    internal static string? Detect(string? fileName, string? parentName = null)
    {
        if (string.IsNullOrWhiteSpace(fileName) && string.IsNullOrWhiteSpace(parentName))
            return null;

        var normalized = (fileName ?? string.Empty).Replace('\\', '/');
        var name = Path.GetFileName(normalized).ToLowerInvariant();
        var directory = parentName ?? Path.GetFileName(Path.GetDirectoryName(normalized));
        return name switch
        {
            "config" when string.Equals(directory, ".git", StringComparison.OrdinalIgnoreCase) => "text/x-git-config",
            "config" when string.Equals(directory, ".ssh", StringComparison.OrdinalIgnoreCase) => "text/x-ssh-config",
            "settings.json" or "launch.json" or "tasks.json"
                when string.Equals(directory, ".vscode", StringComparison.OrdinalIgnoreCase) => "application/jsonc",
            "ssh_config" => "text/x-ssh-config",
            "fstab" => "text/x-fstab",
            "termcap" or "printcap" => "text/x-bsd-capability",
            "rc.conf" or "rc.conf.local" => "text/x-rc-conf",
            "web.config" or "app.config" or "nuget.config" => "application/x-skycd-xml-config",
            _ => null
        };
    }
}

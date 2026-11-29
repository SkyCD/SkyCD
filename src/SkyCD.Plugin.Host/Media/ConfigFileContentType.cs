using System;
using System.IO;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Identifies named configuration files whose extension alone cannot route a media provider.</summary>
public static class ConfigFileContentType
{
    public static string? Detect(string fileName, string? parentName = null)
    {
        var normalized = fileName.Replace('\\', '/');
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

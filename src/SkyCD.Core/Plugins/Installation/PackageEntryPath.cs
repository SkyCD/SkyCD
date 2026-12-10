using System;
using System.IO;
using System.Linq;

namespace SkyCD.Core.Plugins.Installation;

/// <summary>Applies the same entry name rules in the installer and the release validator.</summary>
internal static class PackageEntryPath
{
    internal static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var candidate = raw.Replace('\\', '/').Trim();
        if (Path.IsPathRooted(candidate) || candidate.StartsWith('/') || candidate.Contains(':'))
        {
            return false;
        }

        var segments = candidate.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(static segment => segment == ".." || segment.Any(char.IsControl)))
        {
            return false;
        }

        normalized = string.Join('/', segments.Where(static segment => segment != "."));
        return normalized.Length > 0;
    }

    internal static bool TryResolveUnderRoot(string root, string normalized, out string fullPath)
    {
        fullPath = Path.GetFullPath(Path.Combine(root, normalized));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var rootWithSeparator = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(rootWithSeparator, comparison) || string.Equals(fullPath, root, comparison);
    }
}

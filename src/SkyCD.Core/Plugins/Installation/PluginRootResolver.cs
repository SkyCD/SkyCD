using System;
using System.Collections.Generic;
using System.IO;
using SkyCD.Core.DependencyInjection.Registrators;

namespace SkyCD.Core.Plugins.Installation;

/// <summary>
/// Single source for plugin discovery and install roots, including the legacy Marketplace plugin folder.
/// Hosts append the legacy root through this component so installer ownership, desktop discovery and the CLI
/// apply the same path splitting, normalization and deduplication rules.
/// </summary>
public static class PluginRootResolver
{
    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The legacy Marketplace plugin root derived from the shared plugin install layout.</summary>
    public static string LegacyMarketplaceRoot =>
        PluginServiceRegistrator.CreatePluginInstallLayout().PluginRoot;

    /// <summary>
    /// Splits a configured path list into normalized absolute roots, preserving order and removing duplicates.
    /// </summary>
    public static IReadOnlyList<string> SplitConfiguredRoots(string? configuredPath)
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var part in (configuredPath ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = NormalizeRoot(part);
            if (seen.Add(normalized))
            {
                roots.Add(normalized);
            }
        }

        return roots;
    }

    /// <summary>
    /// All roots a configured install or discovery pass searches: the configured folders (or the host default
    /// when none is configured) followed by the legacy Marketplace root.
    /// </summary>
    public static IReadOnlyList<string> ResolveRoots(string? configuredPath, string defaultRoot,
        bool includeMissingLegacyRoot = true)
    {
        var roots = new List<string>(SplitConfiguredRoots(configuredPath));
        if (roots.Count == 0)
        {
            roots.Add(NormalizeRoot(defaultRoot));
        }

        var legacy = NormalizeRoot(LegacyMarketplaceRoot);
        if ((includeMissingLegacyRoot || Directory.Exists(legacy)) &&
            !ContainsRoot(roots, legacy))
        {
            roots.Add(legacy);
        }

        return roots;
    }

    /// <summary>
    /// Returns a discovery path string with the existing legacy Marketplace root appended once, after
    /// normalizing the configured entries and removing duplicates.
    /// </summary>
    public static string AppendLegacyMarketplaceRoot(string? configuredPath, string? legacyRoot = null)
    {
        var roots = new List<string>(SplitConfiguredRoots(configuredPath));
        var legacy = NormalizeRoot(legacyRoot ?? LegacyMarketplaceRoot);
        if (Directory.Exists(legacy) && !ContainsRoot(roots, legacy))
        {
            roots.Add(legacy);
        }

        return string.Join(Path.PathSeparator, roots);
    }

    private static bool ContainsRoot(List<string> roots, string root) =>
        roots.Exists(existing => PathComparer.Equals(existing, root));

    private static string NormalizeRoot(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}

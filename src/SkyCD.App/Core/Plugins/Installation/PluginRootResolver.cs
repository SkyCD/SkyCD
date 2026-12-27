using System;
using System.Collections.Generic;
using System.IO;
using NuGet.Versioning;

using FsPath = SkyCD.IO.FileSystem.Path;

namespace SkyCD.Core.Plugins.Installation;

/// <summary>
/// Single source for plugin discovery and install roots, including the legacy Marketplace plugin folder.
/// Hosts append the legacy root through this component so installer ownership, desktop discovery and the CLI
/// apply the same path splitting, normalization and deduplication rules.
/// </summary>
public static class PluginRootResolver
{
    /// <summary>Overrides local application data for the catalog plugin root, staging area and receipts.</summary>
    public const string PluginStateDirectoryEnvironmentVariable = "SKYCD_PLUGIN_STATE_DIRECTORY";

    internal static string GetStateRoot()
    {
        var stateRoot = Environment.GetEnvironmentVariable(PluginStateDirectoryEnvironmentVariable);
        return string.IsNullOrWhiteSpace(stateRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "plugin-state")
            : Path.GetFullPath(stateRoot);
    }

    /// <summary>The default marketplace installation directory.</summary>
    public static string LegacyMarketplaceRoot => Path.Combine(GetStateRoot(), "plugins");

    /// <summary>Stage outside discovery and preserve the numeric version folder across prereleases.</summary>
    public static string GetStagingRoot(NuGetVersion hostVersion) =>
        Path.Combine(GetStateRoot(), "staging", hostVersion.Version.ToString(3));

    /// <summary>
    /// Splits a configured path list into normalized absolute roots, preserving order and removing duplicates.
    /// </summary>
    public static IReadOnlyList<string> SplitConfiguredRoots(string? configuredPath) =>
        FsPath.SplitPathList(configuredPath);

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
            roots.Add(FsPath.NormalizeAbsolute(defaultRoot));
        }

        var legacy = FsPath.NormalizeAbsolute(LegacyMarketplaceRoot);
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
        var legacy = FsPath.NormalizeAbsolute(legacyRoot ?? LegacyMarketplaceRoot);
        if (Directory.Exists(legacy) && !ContainsRoot(roots, legacy))
        {
            roots.Add(legacy);
        }

        return string.Join(Path.PathSeparator, roots);
    }

    private static bool ContainsRoot(List<string> roots, string root) =>
        roots.Exists(existing => FsPath.Comparer.Equals(existing, root));

}

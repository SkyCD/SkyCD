using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyCD.Runtime.PluginMarketplace.Installation;

namespace SkyCD.App.Plugins;

/// <summary>What can be removed for a plugin that the catalog installer does not own.</summary>
internal enum ExternalPluginRemovalPlanKind
{
    /// <summary>The recorded folder holds only this plugin, so the whole folder can be deleted.</summary>
    DeleteFolder,

    /// <summary>The folder is shared or nested, so only the plugin's own entry assembly is deleted.</summary>
    DeleteAssembly,

    /// <summary>The plugin files are gone; only the stale registration is left.</summary>
    RemoveRegistration,

    /// <summary>The files cannot be attributed safely, so nothing is removed.</summary>
    KeepFiles
}

internal enum ExternalPluginRemovalPlanReason
{
    None,
    MissingFiles,
    MultipleLocations,
    UnsupportedLocation,
    SharedFiles,
    CatalogOwned
}

internal sealed record ExternalPluginRemovalPlan(
    ExternalPluginRemovalPlanKind Kind,
    string? Folder,
    ExternalPluginRemovalPlanReason Reason);

/// <summary>
/// Finds the files of a plugin that has no catalog receipt and decides whether they can be deleted without
/// touching another plugin. A folder that holds only this plugin is deleted whole; a shared or nested folder
/// loses just the plugin's entry assembly, which is enough to stop discovery from loading it. Only a plugin
/// whose files are already gone has its registration removed without a file deletion, because removing the
/// registration of a still-discoverable plugin would not survive the next scan.
/// </summary>
internal static class ExternalPluginRemovalPlanner
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static ExternalPluginRemovalPlan Plan(
        string pluginId,
        string? lastAssemblyPath,
        string? installedFolder,
        IReadOnlyList<string> pluginRoots,
        IReadOnlyCollection<string> otherPluginAssemblyFileNames,
        IReadOnlyCollection<string> otherPluginAssemblyLocations)
    {
        var roots = NormalizeRoots(pluginRoots);
        var entryFileName = ResolveFileName(lastAssemblyPath);
        var entryPath = ResolveFullPath(lastAssemblyPath);
        var candidates = ResolveCandidateFolders(roots, pluginId, installedFolder, entryFileName);

        if (candidates.Count == 0)
        {
            return new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.RemoveRegistration, null,
                ExternalPluginRemovalPlanReason.MissingFiles);
        }

        if (candidates.Count > 1)
        {
            return new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.KeepFiles, null,
                ExternalPluginRemovalPlanReason.MultipleLocations);
        }

        var folder = candidates[0];
        var entryInFolder = entryPath is not null && IsWithin(folder, entryPath) && File.Exists(entryPath);
        var entryUnderRoot = entryPath is not null && roots.Any(root => IsWithin(root, entryPath));

        if (!roots.Any(root => IsDirectChildOf(root, folder)))
        {
            return entryInFolder && entryUnderRoot
                ? new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.DeleteAssembly, folder,
                    ExternalPluginRemovalPlanReason.UnsupportedLocation)
                : new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.KeepFiles, folder,
                    ExternalPluginRemovalPlanReason.UnsupportedLocation);
        }

        // Any receipt means the folder is catalog-managed; the catalog uninstall already refused it.
        if (File.Exists(Path.Combine(folder, PluginInstallLayout.ReceiptFileName)))
        {
            return new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.KeepFiles, folder,
                ExternalPluginRemovalPlanReason.CatalogOwned);
        }

        if (otherPluginAssemblyLocations.Any(location => IsWithin(folder, location)) ||
            otherPluginAssemblyFileNames.Any(fileName => ContainsFile(folder, fileName)))
        {
            return entryInFolder
                ? new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.DeleteAssembly, folder,
                    ExternalPluginRemovalPlanReason.SharedFiles)
                : new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.KeepFiles, folder,
                    ExternalPluginRemovalPlanReason.SharedFiles);
        }

        return new ExternalPluginRemovalPlan(ExternalPluginRemovalPlanKind.DeleteFolder, folder,
            ExternalPluginRemovalPlanReason.None);
    }

    private static IReadOnlyList<string> NormalizeRoots(IReadOnlyList<string> pluginRoots) => pluginRoots
        .Where(static root => !string.IsNullOrWhiteSpace(root))
        .Select(static root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))
        .Distinct(PathComparer)
        .ToArray();

    private static string? ResolveFileName(string? lastAssemblyPath)
    {
        if (string.IsNullOrWhiteSpace(lastAssemblyPath))
        {
            return null;
        }

        var fileName = Path.GetFileName(lastAssemblyPath);
        return string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? null
            : fileName;
    }

    private static string? ResolveFullPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return null;
        }
    }

    // The folder recorded by the last discovery is exact; searching by file name is only the fallback for
    // descriptors written before folders were persisted or for files that have been moved since.
    private static List<string> ResolveCandidateFolders(IReadOnlyList<string> roots, string pluginId,
        string? installedFolder, string? entryFileName)
    {
        var recorded = ResolveFullPath(installedFolder);
        if (recorded is not null && Directory.Exists(recorded))
        {
            return [recorded];
        }

        return FindCandidateFolders(roots, pluginId, entryFileName);
    }

    private static List<string> FindCandidateFolders(IReadOnlyList<string> roots, string pluginId,
        string? entryFileName)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            if (PluginInstallLayout.IsValidPluginId(pluginId))
            {
                var conventional = Path.TrimEndingDirectorySeparator(Path.Combine(root, pluginId));
                if (Directory.Exists(conventional) && seen.Add(conventional))
                {
                    candidates.Add(conventional);
                }
            }

            if (entryFileName is null)
            {
                continue;
            }

            foreach (var file in FindFiles(root, entryFileName))
            {
                var folder = Path.GetDirectoryName(file);
                if (folder is not null && seen.Add(folder))
                {
                    candidates.Add(folder);
                }
            }
        }

        return candidates;
    }

    private static IReadOnlyList<string> FindFiles(string root, string fileName)
    {
        string[] matches;
        try
        {
            matches = Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or DirectoryNotFoundException)
        {
            return [];
        }

        return matches
            .Where(file => !IsBelowTransientFolder(root, file))
            .Select(static file => Path.GetFullPath(file))
            .ToArray();
    }

    // Backups, replacements and interrupted uninstalls are transient siblings that discovery ignores.
    private static bool IsBelowTransientFolder(string root, string file)
    {
        var relative = Path.GetRelativePath(root, file);
        return relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
            .SkipLast(1)
            .Any(static segment => segment.StartsWith('.'));
    }

    private static bool IsDirectChildOf(string root, string folder) =>
        string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)),
            Path.TrimEndingDirectorySeparator(root), PathComparison);

    private static bool IsWithin(string folder, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return fullPath.Equals(fullFolder, PathComparison) ||
               fullPath.StartsWith(fullFolder + Path.DirectorySeparatorChar, PathComparison);
    }

    private static bool ContainsFile(string folder, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        try
        {
            return Directory.EnumerateFiles(folder, fileName, SearchOption.AllDirectories).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or DirectoryNotFoundException)
        {
            // An unreadable folder cannot prove exclusivity, so treat it as shared.
            return true;
        }
    }
}

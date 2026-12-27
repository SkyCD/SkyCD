using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkyCD.Core.Localization;
using SkyCD.UI.Localization;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;

namespace SkyCD.Presentation.Sources;

/// <summary>
/// Resolves a cataloged entry back to its recorded source location. When the original media is offline
/// or the item moved, the entry's path relative to its volume root is retried against user-defined
/// alternate roots, so a cataloged file opens from a copy without changing the catalog entry.
/// </summary>
public sealed class OriginalLocationService
{
    /// <summary>
    /// Internal catalog property holding the alternate volume roots. It is a JSON string array so the
    /// paths travel with the volume entry and survive repository recreation.
    /// </summary>
    public const string AlternateSourcePathsPropertyKey = "skycd.alternate_source_paths";

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Func<string, bool> fileExists;
    private readonly Func<string, bool> directoryExists;
    private readonly Action<string> openPath;

    public OriginalLocationService(
        Func<string, bool>? fileExists = null,
        Func<string, bool>? directoryExists = null,
        Action<string>? openPath = null)
    {
        this.fileExists = fileExists ?? File.Exists;
        this.directoryExists = directoryExists ?? Directory.Exists;
        this.openPath = openPath ?? ShellPathLauncher.Open;
    }

    /// <summary>True for a fully qualified local path; source addresses such as <c>ftp://</c> are not volumes.</summary>
    public static bool IsLocalFullPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.Contains("://", StringComparison.Ordinal) &&
        Path.IsPathFullyQualified(path);

    /// <summary>Reads the persisted alternate roots of a volume entry, dropping anything unusable.</summary>
    public static IReadOnlyList<string> ReadAlternateSourcePaths(CatalogDocument root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!root.Properties.TryGetValue(AlternateSourcePathsPropertyKey, out var value) || value is null)
        {
            return [];
        }

        var text = value as string ?? value.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        try
        {
            return NormalizeSourcePaths(JsonSerializer.Deserialize<string[]>(text) ?? []);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Returns a copy of the volume entry carrying the given alternate roots and the current projections.</summary>
    public static CatalogDocument WithAlternateSourcePaths(CatalogDocument root, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(root);

        var normalized = NormalizeSourcePaths(paths);
        var properties = new PropertiesCollection(root.Properties);
        if (normalized.Count == 0)
        {
            properties.Remove(AlternateSourcePathsPropertyKey);
        }
        else
        {
            properties[AlternateSourcePathsPropertyKey] = JsonSerializer.Serialize(normalized);
        }

        return root.WithProperties(properties);
    }

    /// <summary>Trims, validates, normalizes and de-duplicates source roots without touching the file system.</summary>
    public static IReadOnlyList<string> NormalizeSourcePaths(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var normalized = new List<string>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var path in paths)
        {
            if (!IsLocalFullPath(path))
            {
                continue;
            }

            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path!.Trim()));
            if (seen.Add(full))
            {
                normalized.Add(full);
            }
        }

        return normalized;
    }

    /// <summary>
    /// Finds the volume root of an entry and resolves every candidate path, without checking whether
    /// the candidates exist so a host can show what was attempted.
    /// </summary>
    public OriginalLocationTarget Resolve(CatalogDocument entry, IReadOnlyList<CatalogDocument> catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);

        var byId = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        foreach (var document in catalog)
        {
            byId.TryAdd(document.Id, document);
        }

        var root = FindRoot(entry, byId);
        var recorded = ReadRecordedSourcePath(root);
        var original = IsLocalFullPath(recorded)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(recorded!.Trim()))
            : null;
        var relative = TryResolveRelativePath(entry, root, original, byId);
        var candidates = BuildCandidates(entry, original, ReadAlternateSourcePaths(root), relative);
        return new OriginalLocationTarget(entry, root, original, relative, candidates);
    }

    /// <summary>Resolves and opens the entry, retrying against every candidate root in declared order.</summary>
    public OriginalLocationAttempt Open(CatalogDocument entry, IReadOnlyList<CatalogDocument> catalog)
    {
        var target = Resolve(entry, catalog);
        if (target.Candidates.Count == 0)
        {
            return new OriginalLocationAttempt(OriginalLocationStatus.NoSourcePath, target, null, null);
        }

        foreach (var candidate in target.Candidates)
        {
            if (!Exists(candidate.FullPath, entry.Type))
            {
                continue;
            }

            try
            {
                openPath(candidate.FullPath);
            }
            catch (UnauthorizedAccessException exception)
            {
                return new OriginalLocationAttempt(OriginalLocationStatus.AccessDenied, target, candidate.FullPath,
                    LocalizationService.Current.DescribeException(exception));
            }
            catch (Exception exception)
            {
                // A missing shell association or an unreadable handler must not crash the browser.
                return new OriginalLocationAttempt(OriginalLocationStatus.Failed, target, candidate.FullPath,
                    LocalizationService.Current.DescribeException(exception));
            }

            return new OriginalLocationAttempt(OriginalLocationStatus.Opened, target, candidate.FullPath, null);
        }

        return new OriginalLocationAttempt(OriginalLocationStatus.Missing, target, null, null);
    }

    internal static bool Supports(CatalogDocumentType type) =>
        type is CatalogDocumentType.File or CatalogDocumentType.Media or CatalogDocumentType.Folder
            or CatalogDocumentType.NetworkFolder or CatalogDocumentType.NetworkResource;

    private bool Exists(string path, CatalogDocumentType type) =>
        type switch
        {
            CatalogDocumentType.File => fileExists(path),
            CatalogDocumentType.Media or CatalogDocumentType.NetworkResource => fileExists(path) || directoryExists(path),
            CatalogDocumentType.Folder or CatalogDocumentType.NetworkFolder => directoryExists(path),
            _ => false
        };

    private static CatalogDocument FindRoot(CatalogDocument entry, IReadOnlyDictionary<string, CatalogDocument> byId)
    {
        var current = entry;
        var visited = new HashSet<string>(StringComparer.Ordinal) { current.Id };
        while (!string.IsNullOrWhiteSpace(current.ParentId) &&
               byId.TryGetValue(current.ParentId, out var parent) && visited.Add(parent.Id))
        {
            current = parent;
        }

        return current;
    }

    private static string? ReadRecordedSourcePath(CatalogDocument root)
    {
        foreach (var key in new[] { KnownPropertyKeys.RootDirectory, KnownPropertyKeys.FullName })
        {
            if (root.Properties.TryGetValue(key, out var value) && value is not null &&
                !string.IsNullOrWhiteSpace(value.ToString()))
            {
                return value.ToString()!.Trim();
            }
        }

        return null;
    }

    private static string? TryResolveRelativePath(CatalogDocument entry, CatalogDocument root,
        string? originalSourcePath, IReadOnlyDictionary<string, CatalogDocument> byId)
    {
        // The recorded full name already reflects where the scan found the item, including any path
        // below the volume root that differs from the catalog display names.
        if (originalSourcePath is not null && TryGetRecordedFullName(entry) is { } recordedFullName &&
            TryRelativeBelow(originalSourcePath, recordedFullName) is { } fromRecorded)
        {
            return fromRecorded;
        }

        var segments = new List<string>();
        var current = entry;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (!string.Equals(current.Id, root.Id, StringComparison.Ordinal))
        {
            if (!visited.Add(current.Id) || string.IsNullOrWhiteSpace(current.ParentId) ||
                !byId.TryGetValue(current.ParentId, out var parent))
            {
                return null;
            }

            segments.Add(current.Name);
            current = parent;
        }

        segments.Reverse();
        return segments.Count == 0 ? string.Empty : Path.Combine(segments.ToArray());
    }

    private static IReadOnlyList<OriginalLocationCandidate> BuildCandidates(CatalogDocument entry,
        string? originalSourcePath, IReadOnlyList<string> alternateSourcePaths, string? relativePath)
    {
        var candidates = new List<OriginalLocationCandidate>();
        if (relativePath is not null)
        {
            if (originalSourcePath is not null && TryCombineBelow(originalSourcePath, relativePath, out var originalFull))
            {
                candidates.Add(new OriginalLocationCandidate(originalFull, originalSourcePath, IsOriginal: true));
            }

            foreach (var alternate in alternateSourcePaths)
            {
                if (!TryCombineBelow(alternate, relativePath, out var alternateFull) ||
                    candidates.Any(candidate => string.Equals(candidate.FullPath, alternateFull, PathComparison)))
                {
                    continue;
                }

                candidates.Add(new OriginalLocationCandidate(alternateFull, alternate, IsOriginal: false));
            }
        }
        else if (TryGetRecordedFullName(entry) is { } recordedFullName)
        {
            // A catalog imported without an intact parent chain still knows where the item once was.
            candidates.Add(new OriginalLocationCandidate(recordedFullName, null, IsOriginal: true));
        }

        return candidates;
    }

    private static string? TryGetRecordedFullName(CatalogDocument entry)
    {
        if (!entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) || value is null)
        {
            return null;
        }

        var path = value.ToString()?.Trim();
        return IsLocalFullPath(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path!)) : null;
    }

    private static string? TryRelativeBelow(string basePath, string fullPath)
    {
        var normalizedBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(basePath));
        if (string.Equals(fullPath, normalizedBase, PathComparison))
        {
            return string.Empty;
        }

        var prefix = normalizedBase + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, PathComparison) ? fullPath[prefix.Length..] : null;
    }

    private static bool TryCombineBelow(string basePath, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (Path.IsPathRooted(relativePath))
        {
            return false;
        }

        string combined;
        string normalizedBase;
        try
        {
            normalizedBase = Path.GetFullPath(basePath);
            combined = Path.GetFullPath(Path.Combine(normalizedBase, relativePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        var trimmedBase = Path.TrimEndingDirectorySeparator(normalizedBase);
        if (string.Equals(combined, trimmedBase, PathComparison))
        {
            fullPath = combined;
            return true;
        }

        // A catalog name such as ".." must never escape the declared source root.
        var isVolumeRoot = string.Equals(trimmedBase, Path.GetPathRoot(trimmedBase), PathComparison);
        var prefix = isVolumeRoot ? trimmedBase : trimmedBase + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(prefix, PathComparison))
        {
            return false;
        }

        fullPath = combined;
        return true;
    }
}

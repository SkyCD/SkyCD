using SkyCD.Presentation.MediaCache;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

public static class CatalogFindService
{
    // TreeRepository releases a snapshot when the catalog changes. Keep its search paths for exactly that lifetime.
    private static readonly ConditionalWeakTable<IReadOnlyList<CatalogDocument>, SnapshotPaths> pathCache = new();

    public static IReadOnlyList<CatalogFindResult> Search(IReadOnlyList<CatalogDocument> documents, string? query) =>
        Search(documents, query, fieldProvider: null);

    /// <summary>
    /// Finds entries whose catalog path matches, and additionally entries whose contributed fields match.
    /// Field matching is delegated entirely to <paramref name="fieldProvider"/>, so the search never needs to
    /// know which plugin captured a value or what media format it describes.
    /// </summary>
    public static IReadOnlyList<CatalogFindResult> Search(
        IReadOnlyList<CatalogDocument> documents,
        string? query,
        ICatalogSearchFieldProvider? fieldProvider,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || documents.Count == 0) return [];

        var trimmed = query.Trim();
        var fieldLookup = fieldProvider?.OpenLookup();
        var byId = BuildLookup(documents);

        return documents.Select(document =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Match(ProjectPath(document, byId), trimmed, fieldLookup);
            })
            .Where(static result => result is not null)
            .Select(static result => result!)
            .OrderBy(static result => result.FullPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static result => result.Document.Id, StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<CatalogFindResult> SearchSnapshot(
        IReadOnlyList<CatalogDocument> documents, string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query) || documents.Count == 0) return [];

        var trimmed = query.Trim();
        var paths = pathCache.GetValue(documents, static _ => new SnapshotPaths()).GetPaths(documents, cancellationToken);
        var matches = new List<CatalogFindResult>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Match(path, trimmed, fieldLookup: null) is { } match)
                matches.Add(match);
        }

        return matches;
    }

    private static Dictionary<string, CatalogDocument> BuildLookup(IReadOnlyList<CatalogDocument> documents) =>
        documents.Where(static document => !string.IsNullOrWhiteSpace(document.Id))
            .GroupBy(static document => document.Id, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);


    private static CatalogPath ProjectPath(
        CatalogDocument document, IReadOnlyDictionary<string, CatalogDocument> byId)
    {
        var parts = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        CatalogDocument? current = document;
        while (current is not null && visited.Add(current.Id))
        {
            if (!string.IsNullOrWhiteSpace(current.Name)) parts.Push(current.Name);
            current = !string.IsNullOrWhiteSpace(current.ParentId) && byId.TryGetValue(current.ParentId, out var parent)
                ? parent
                : null;
        }

        var pathParts = parts.ToArray();
        var path = string.Join(" / ", pathParts);
        var context = pathParts.Length > 1 ? string.Join(" / ", pathParts[..^1]) : path;

        return new CatalogPath(document, path, context);
    }

    private static CatalogFindResult? Match(CatalogPath path, string query, CatalogSearchFieldLookup? fieldLookup)
    {
        if (Matches(path.FullPath, query))
            return new CatalogFindResult(path.Document, path.FullPath, path.Context);

        var matchedField = FindMatchingField(path.Document, query, fieldLookup);
        return matchedField is null ? null : new CatalogFindResult(path.Document, path.FullPath, path.Context)
        {
            MatchedField = matchedField
        };
    }

    private readonly record struct CatalogPath(CatalogDocument Document, string FullPath, string Context);

    private sealed class SnapshotPaths
    {
        private CatalogPath[]? paths;

        internal CatalogPath[] GetPaths(IReadOnlyList<CatalogDocument> documents, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref paths) is { } existing)
                return existing;

            cancellationToken.ThrowIfCancellationRequested();
            var byId = BuildLookup(documents);
            var results = documents.Select(document =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ProjectPath(document, byId);
                })
                .OrderBy(static result => result.FullPath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static result => result.Document.Id, StringComparer.Ordinal)
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            return Interlocked.CompareExchange(ref paths, results, null) ?? results;
        }
    }

    internal static string? FindMatchingField(
        CatalogDocument document,
        string query,
        CatalogSearchFieldLookup? fieldLookup)
    {
        foreach (var (key, value) in document.Properties)
        {
            if (CatalogMetadataProperties.IsSearchableProperty(key, value) && Matches(value?.ToString(), query))
            {
                return key;
            }
        }

        if (fieldLookup is null) return null;

        foreach (var field in fieldLookup(document))
        {
            if (Matches(field.Value, query) || Matches(field.Key, query))
            {
                return field.Key;
            }
        }

        return null;
    }

    internal static bool Matches(string? value, string query) =>
        !string.IsNullOrEmpty(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);
}

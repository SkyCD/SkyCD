using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Dom;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.OnlineMetadata.Parsing;

/// <summary>Resolves exact title searches to a single provider detail page before parsing metadata.</summary>
internal static class TitleLookup
{
    public static string? ReadQuery(MetadataTarget target, IDictionary<string, string>? properties) =>
        target.Kind == MetadataTargetKind.Text ? target.Value
            : properties?.TryGetValue("Query", out var query) == true ? query : null;

    public static string ReadSuggestionTitle(string fileName, IReadOnlyDictionary<string, string> properties) =>
        properties.TryGetValue("Title", out var title) && !string.IsNullOrWhiteSpace(title)
            ? title.Trim() : Path.GetFileNameWithoutExtension(fileName);

    public static bool IsDetailUrl(string? url, string[] hosts, Func<Uri, string?> detailUrl) =>
        MetadataTarget.MatchesHost(url, hosts) && detailUrl(new Uri(url!)) is not null;

    public static string? ReadNumericPathId(Uri uri, string prefix)
    {
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var id = uri.AbsolutePath[prefix.Length..].TrimEnd('/');
        return IsNumericId(id) ? id : null;
    }

    public static bool IsNumericId(string? id) => !string.IsNullOrEmpty(id) && id.All(char.IsAsciiDigit);

    public static async Task<IReadOnlyList<OnlineMetadataCandidate>> SearchAsync(IHttpClient http,
        Uri searchUrl, string query, string[] hosts, Func<Uri, string?> readId, CancellationToken cancellationToken)
    {
        var document = PageMeta.Parse(await http.GetStringAsync(searchUrl, cancellationToken).ConfigureAwait(false));
        if (document is null) return [];

        var title = NormalizeTitle(query);
        var candidates = new Dictionary<string, OnlineMetadataCandidate>(StringComparer.Ordinal);
        foreach (var link in document.QuerySelectorAll("a[href]"))
        {
            var label = NormalizeTitle(link.TextContent);
            if (label.Length == 0 || !Uri.TryCreate(searchUrl, link.GetAttribute("href"), out var uri) ||
                !MetadataTarget.MatchesHost(uri.AbsoluteUri, hosts))
                continue;

            var id = readId(uri);
            if (!IsNumericId(id) || id!.TrimStart('0').Length == 0) continue;

            // ANN includes the work type in the link. IMDb and AniDB can list additional
            // information in the result row beside the title link.
            var qualifier = link.QuerySelector("i");
            var details = NormalizeTitle(qualifier?.TextContent ?? string.Empty);
            if (details.Length > 0 && label.EndsWith(details, StringComparison.Ordinal))
                label = label[..^details.Length].TrimEnd();
            else if (link.Closest("li.ipc-metadata-list-summary-item, tr") is { } row)
            {
                details = NormalizeTitle(row.TextContent);
                if (details.StartsWith(label, StringComparison.Ordinal))
                    details = details[label.Length..].TrimStart();
            }
            var exact = string.Equals(label, title, StringComparison.OrdinalIgnoreCase);
            if (label.Length > 0 && (!candidates.TryGetValue(id, out var previous) ||
                (!previous.IsExactTitleMatch && exact)))
            {
                candidates[id] = new(id, label, details.Length == 0 || details == label ? null : details, exact);
            }
        }

        return candidates.Values.ToArray();
    }

    public static async Task<MetadataGatheringResult> GatherAsync(
        IHttpClient http, string sourceId, string? url, string? query, string[] hosts, Func<Uri, string?> detailUrl,
        Action<string, Dictionary<string, string>> parse, CancellationToken cancellationToken)
    {
        if (url is null)
            return MetadataGatheringResult.Failure(sourceId, null, "the source cannot serve this request");

        try
        {
            var requestUri = new Uri(url);
            var body = await http.GetStringAsync(requestUri, cancellationToken).ConfigureAwait(false);
            var isSearch = detailUrl(requestUri) is null;
            if (isSearch)
            {
                var match = FindExactDetailUrl(body, requestUri, query, hosts, detailUrl);
                if (match is null)
                    return MetadataGatheringResult.Failure(sourceId, url, "the search found no unique exact title match");

                url = match;
                body = await http.GetStringAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
            }

            var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            parse(body, facts);
            if (isSearch && !facts.ContainsKey("Title"))
                return MetadataGatheringResult.Failure(sourceId, url, "the detail page did not provide a title");

            return facts.Count == 0
                ? MetadataGatheringResult.Failure(sourceId, url, "the detail page did not provide metadata facts")
                : MetadataGatheringResult.Success(sourceId, url, facts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MetadataGatheringResult.Failure(sourceId, url, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    private static string? FindExactDetailUrl(
        string html, Uri searchUrl, string? query, string[] hosts, Func<Uri, string?> detailUrl)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var document = PageMeta.Parse(html);
        if (document is null) return null;

        var title = NormalizeTitle(query);
        string? match = null;
        foreach (var link in document.QuerySelectorAll("a[href]"))
        {
            var href = link.GetAttribute("href");
            if (!string.Equals(title, NormalizeTitle(link.TextContent), StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(href) ||
                !Uri.TryCreate(searchUrl, href, out var uri) ||
                !MetadataTarget.MatchesHost(uri.AbsoluteUri, hosts) ||
                detailUrl(uri) is not { } candidate)
            {
                continue;
            }

            if (match is not null && match != candidate) return null;
            match = candidate;
        }

        return match;
    }

    private static string NormalizeTitle(string title) =>
        string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

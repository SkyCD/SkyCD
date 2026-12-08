using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Dom;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.OnlineMetadata.Parsing;

/// <summary>Resolves exact title searches to a single provider detail page before parsing metadata.</summary>
internal static class TitleLookup
{
    public static bool IsDetailUrl(string? url, string[] hosts, Func<Uri, string?> detailUrl) =>
        OnlineMetadataRequest.MatchesHost(url, hosts) && detailUrl(new Uri(url!)) is not null;

    public static string? ReadNumericPathId(Uri uri, string prefix)
    {
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var id = uri.AbsolutePath[prefix.Length..].TrimEnd('/');
        return IsNumericId(id) ? id : null;
    }

    public static bool IsNumericId(string? id) => !string.IsNullOrEmpty(id) && id.All(char.IsAsciiDigit);

    public static async Task<OnlineMetadataResult> FetchAsync(
        IHttpClient http, string sourceId, string? url, string? query, string[] hosts, Func<Uri, string?> detailUrl,
        Action<string, DescriptionFacts> parse, CancellationToken cancellationToken)
    {
        if (url is null)
            return OnlineMetadataResult.Failure(sourceId, null, "the source cannot serve this request");

        try
        {
            var requestUri = new Uri(url);
            var body = await http.GetStringAsync(requestUri, cancellationToken).ConfigureAwait(false);
            var isSearch = detailUrl(requestUri) is null;
            if (isSearch)
            {
                var match = FindExactDetailUrl(body, requestUri, query, hosts, detailUrl);
                if (match is null)
                    return OnlineMetadataResult.Failure(sourceId, url, "the search found no unique exact title match");

                url = match;
                body = await http.GetStringAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
            }

            var facts = new DescriptionFacts();
            parse(body, facts);
            if (isSearch && !facts.Has("Title"))
                return OnlineMetadataResult.Failure(sourceId, url, "the detail page did not provide a title");

            var extractedFacts = facts.Snapshot();
            return extractedFacts.Count == 0
                ? OnlineMetadataResult.Failure(sourceId, url, "the detail page did not provide metadata facts")
                : OnlineMetadataResult.Success(sourceId, url, extractedFacts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return OnlineMetadataResult.Failure(sourceId, url, $"{exception.GetType().Name}: {exception.Message}");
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
                !OnlineMetadataRequest.MatchesHost(uri.AbsoluteUri, hosts) ||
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

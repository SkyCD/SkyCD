using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MediaLookup.Parsing;
using SkyCD.Plugin.Metadata.MediaLookup.Sources;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Sources;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MediaLookup;

public sealed class OpenLibraryMetadataPlugin : IOnlineMetadataSourceCapability
{
    private static readonly IWebFetcher DefaultFetcher = new RateLimitedWebFetcher(new HttpWebFetcher());
    private readonly IWebFetcher fetcher;

    public OpenLibraryMetadataPlugin() : this(DefaultFetcher) { }

    internal OpenLibraryMetadataPlugin(IWebFetcher fetcher) => this.fetcher = fetcher;

    public string SourceId => "openlibrary";
    public string DisplayName => "Open Library";
    public IReadOnlyList<string> KnownHosts => ["openlibrary.org"];

    public async Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var query = TaggedMediaQuery.Parse(request.Query);
            if (query is null) return OnlineMetadataResult.Failure(SourceId, null, "Missing book metadata.");
            var isbn = TaggedMediaQuery.Isbn(query.Identifier);
            var authorsToMatch = query.Creator?.Split(';', StringSplitOptions.TrimEntries |
                StringSplitOptions.RemoveEmptyEntries) ?? [];
            if (isbn is null && (string.IsNullOrWhiteSpace(query.Title) || authorsToMatch.Length == 0))
                return OnlineMetadataResult.Failure(SourceId, null, "Missing ISBN or title and author.");

            var search = isbn is not null
                ? $"isbn={Uri.EscapeDataString(isbn)}"
                : $"title={Uri.EscapeDataString(query.Title!)}&author={Uri.EscapeDataString(authorsToMatch[0])}";
            var url = $"https://openlibrary.org/search.json?{search}&fields=key,title,author_name,isbn&limit=20";
            using var json = JsonDocument.Parse(await fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false));
            if (json.RootElement.TryGetProperty("numFoundExact", out var exactCount) &&
                exactCount.ValueKind == JsonValueKind.False)
            {
                return OnlineMetadataResult.Failure(SourceId, null, "No unique book match.");
            }

            var candidates = LookupJson.CompleteResults(json.RootElement, "numFound", "docs")
                .Where(row => isbn is not null
                    ? Values(row, "isbn").Any(value => TaggedMediaQuery.Isbn(value) == isbn)
                    : LookupJson.Same(LookupJson.Text(row, "title"), query.Title) &&
                      SameAuthors(Values(row, "author_name"), authorsToMatch))
                .Where(row => LookupJson.Text(row, "key")?.StartsWith("/works/OL", StringComparison.Ordinal) == true)
                .DistinctBy(row => LookupJson.Text(row, "key")).Take(2).ToArray();
            if (candidates.Length != 1 || LookupJson.Text(candidates[0], "title") is not { Length: > 0 } title)
                return OnlineMetadataResult.Failure(SourceId, null, "No unique book match.");

            var book = candidates[0];
            var facts = new Dictionary<string, string> { ["Title"] = title };
            var authors = string.Join("; ", Values(book, "author_name"));
            if (authors.Length > 0) facts["Authors"] = authors;
            if (isbn is not null) facts["ISBN"] = isbn;
            return OnlineMetadataResult.Success(SourceId, "https://openlibrary.org" + LookupJson.Text(book, "key"), facts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return OnlineMetadataResult.Failure(SourceId, null, exception.GetType().Name);
        }
    }

    private static bool SameAuthors(IEnumerable<string> returnedAuthors, IEnumerable<string> taggedAuthors)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        return returnedAuthors.Select(LookupJson.Normalize).Order(comparer)
            .SequenceEqual(taggedAuthors.Select(LookupJson.Normalize).Order(comparer), comparer);
    }

    private static IEnumerable<string> Values(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var values) &&
        values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()).OfType<string>()
            : [];
}

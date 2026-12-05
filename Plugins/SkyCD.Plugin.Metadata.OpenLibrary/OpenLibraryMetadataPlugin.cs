using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.OpenLibrary.Configuration;
using SkyCD.Plugin.Metadata.OpenLibrary.Views;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.OnlineMetadata.Sources;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.Metadata.OpenLibrary;

public sealed class OpenLibraryMetadataPlugin : IOnlineMetadataSourceCapability, IPluginConfigurationCapability,
    ILocalizationPluginCapability
{
    private const string Id = "openlibrary";
    private static readonly IWebFetcher DefaultFetcher = new RateLimitedWebFetcher(new HttpWebFetcher());
    private readonly IWebFetcher fetcher;

    public OpenLibraryMetadataPlugin() : this(DefaultFetcher) { }

    internal OpenLibraryMetadataPlugin(IWebFetcher fetcher) => this.fetcher = fetcher;

    public string SourceId => Id;
    public string DisplayName => "Open Library";
    public IReadOnlyList<string> KnownHosts => ["openlibrary.org"];
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations => [new(Id, DisplayName)];

    public IReadOnlyDictionary<string, string> GetTranslations() => OpenLibrarySettingsText.Catalogs;

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(request.ConfigurationId, Id, StringComparison.Ordinal))
        {
            throw new ArgumentException("Unknown Open Library configuration page.", nameof(request));
        }

        return Task.FromResult(new PluginConfigurationPage(
            () => new OpenLibrarySettingsView(),
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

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

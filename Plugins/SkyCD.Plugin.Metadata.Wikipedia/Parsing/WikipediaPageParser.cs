using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SkyCD.Plugin.Metadata.Wikipedia.Parsing;

/// <summary>
/// Extracts title, summary and thumbnail facts from the two JSON shapes Wikipedia serves: the REST summary
/// and the action API query page. Malformed or unrelated content simply sets nothing.
/// </summary>
internal static class WikipediaPageParser
{
    private static void AddProperty(Dictionary<string, string> properties, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var trimmed = value.Trim();
        properties.TryAdd(key, trimmed.Length > 4000 ? trimmed[..4000] : trimmed);
    }

    internal static void ParseSummary(string body, Dictionary<string, string> facts)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("extract", out var extract) ||
            String(root, "type") == "disambiguation") return;

        AddProperty(facts, "Title", String(root, "title"));
        AddProperty(facts, "Genre", String(root, "description"));
        AddProperty(facts, "Plot", extract.ToString());
        if (root.TryGetProperty("thumbnail", out var thumbnail) && thumbnail.ValueKind == JsonValueKind.Object)
            AddProperty(facts, "Image", String(thumbnail, "source"));
    }

    internal static string? ParseMatch(string body, string query, HashSet<string> genres,
        IDictionary<string, string> properties, Dictionary<string, string> facts)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("continue", out _) ||
            !root.TryGetProperty("query", out var results) || results.ValueKind != JsonValueKind.Object ||
            !results.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Object)
            return null;

        string? matchedTitle = null;
        JsonElement matchedPage = default;
        foreach (var candidate in pages.EnumerateObject())
        {
            var page = candidate.Value;
            if (!IsArticle(page) || String(page, "title") is not { } title ||
                String(page, "extract") is not { } lead || !WikipediaTitleMatch.Matches(query, title, lead, genres, properties))
                continue;

            if (matchedTitle is not null) return null;
            matchedTitle = title;
            matchedPage = page;
        }

        if (matchedTitle is not null) AddArticleFacts(matchedPage, facts);
        return matchedTitle;
    }

    private static bool IsArticle(JsonElement page) =>
        page.ValueKind == JsonValueKind.Object &&
        !page.TryGetProperty("missing", out _) && !page.TryGetProperty("invalid", out _) &&
        !(page.TryGetProperty("pageprops", out var props) && props.ValueKind == JsonValueKind.Object &&
          props.TryGetProperty("disambiguation", out _));

    private static void AddArticleFacts(JsonElement page, Dictionary<string, string> facts)
    {
        if (page.TryGetProperty("title", out var title) &&
            !title.ToString().StartsWith("No title", StringComparison.OrdinalIgnoreCase))
            AddProperty(facts, "Title", title.ToString());
        if (page.TryGetProperty("extract", out var extract))
            AddProperty(facts, "Plot", extract.ToString());
        if (page.TryGetProperty("thumbnail", out var thumbnail) && thumbnail.ValueKind == JsonValueKind.Object)
            AddProperty(facts, "Image", String(thumbnail, "source"));
    }

    private static string? String(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

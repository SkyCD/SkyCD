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

    public static void Parse(string body, Dictionary<string, string> facts)
    {
        if (string.IsNullOrWhiteSpace(body)) return;
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(body);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        if (root.TryGetProperty("extract", out var summaryExtract))
        {
            if (String(root, "type") == "disambiguation") return;
            AddProperty(facts, "Title", String(root, "title"));
            AddProperty(facts, "Genre", String(root, "description"));
            AddProperty(facts, "Plot", summaryExtract.ToString());
            if (root.TryGetProperty("thumbnail", out var thumb) && thumb.ValueKind == JsonValueKind.Object)
                AddProperty(facts, "Image", String(thumb, "source"));
            return;
        }

        if (!root.TryGetProperty("query", out var query) ||
            !query.TryGetProperty("pages", out var pages) ||
            pages.ValueKind != JsonValueKind.Object) return;

        var candidates = pages.EnumerateObject();
        if (!candidates.MoveNext()) return;
        var page = candidates.Current.Value;
        if (candidates.MoveNext() || page.ValueKind != JsonValueKind.Object) return;
        if (page.TryGetProperty("missing", out _) || page.TryGetProperty("invalid", out _) ||
            (page.TryGetProperty("pageprops", out var props) && props.ValueKind == JsonValueKind.Object &&
             props.TryGetProperty("disambiguation", out _))) return;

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

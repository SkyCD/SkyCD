using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.Shared.MediaMetadata;

namespace SkyCD.Plugin.Metadata.Imdb.Parsing;

/// <summary>Applies the shared meta / JSON-LD extraction and IMDb's own genre anchors and heading fallback.</summary>
internal static class ImdbPageParser
{
    public static void Parse(string body, Dictionary<string, string> facts)
    {
        var doc = PageMeta.Parse(body);
        if (doc is null) return;
        PageMeta.Apply(body, facts);

        if (!facts.ContainsKey("Genre"))
        {
            var genres = doc.QuerySelectorAll("a[href*=\"search/title/?genres=\"]")
                .Select(anchor => anchor.TextContent.Trim())
                .Where(text => text.Length > 0 && text.Length < 40)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToArray();
            if (genres.Length > 0) facts.SetIfMissing("Genre", string.Join("|", genres));
        }

        if (!facts.ContainsKey("Title"))
        {
            var heading = doc.QuerySelector("h1")?.TextContent;
            if (!string.IsNullOrWhiteSpace(heading)) facts.SetIfMissing("Title", heading);
        }
    }
}

using System.Collections.Generic;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using System;
using System.Linq;
using SkyCD.Plugin.Shared.MediaMetadata;

namespace SkyCD.Plugin.Metadata.AnimeNewsNetwork.Parsing;

/// <summary>Applies the shared meta / JSON-LD extraction, then fills gaps from ANN's profile table.</summary>
internal static class AnimeNewsNetworkPageParser
{
    public static void Parse(string body, Dictionary<string, string> facts)
    {
        var doc = PageMeta.Parse(body);
        if (doc is null) return;
        PageMeta.Apply(body, facts);

        var box = Infobox.Read(doc);
        if (!facts.ContainsKey("Type")) facts.SetIfMissing("Type", Infobox.Find(box, "type", "format"));
        if (!facts.ContainsKey("Episodes")) facts.SetIfMissing("Episodes", ReadInfoValue(doc, "#infotype-3"));
        if (!facts.ContainsKey("Runtime")) facts.SetIfMissing("Runtime", ReadInfoValue(doc, "#infotype-4"));
        if (!facts.ContainsKey("Studio")) facts.SetIfMissing("Studio", ReadCredit(doc, "company", "Animation Production", "Studio"));
        if (!facts.ContainsKey("Director")) facts.SetIfMissing("Director", ReadCredit(doc, "staff", "Director", "Series Director"));
        if (!facts.ContainsKey("Plot")) facts.SetIfMissing("Plot", Infobox.Find(box, "plotsummary", "description"));
    }

    private static string? ReadInfoValue(AngleSharp.Dom.IDocument doc, string selector)
    {
        return doc.QuerySelector(selector)?.QuerySelector("span")?.TextContent.Trim();
    }

    private static string? ReadCredit(AngleSharp.Dom.IDocument doc, string creditKind, params string[] labels)
    {
        foreach (var entry in doc.QuerySelectorAll($"[data-encyc-credits$='{creditKind}'] .ENTAB"))
        {
            var label = entry.QuerySelector("b")?.TextContent.Trim().TrimEnd(':');
            if (label is null || !labels.Contains(label, StringComparer.OrdinalIgnoreCase)) continue;

            var value = entry.QuerySelector("a")?.TextContent.Trim();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }

        return null;
    }
}

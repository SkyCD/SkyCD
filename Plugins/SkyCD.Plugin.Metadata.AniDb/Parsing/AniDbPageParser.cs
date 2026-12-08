using System.Collections.Generic;
using SkyCD.Plugin.OnlineMetadata.Parsing;

namespace SkyCD.Plugin.Metadata.AniDb.Parsing;

/// <summary>Applies the shared meta / JSON-LD extraction, then fills gaps from AniDB's infobox lists.</summary>
internal static class AniDbPageParser
{
    public static void Parse(string body, Dictionary<string, string> facts)
    {
        var doc = PageMeta.Parse(body);
        if (doc is null) return;
        PageMeta.Apply(body, facts);

        var box = Infobox.Read(doc);
        if (!facts.ContainsKey("Type")) PageMeta.AddProperty(facts, "Type", Infobox.Find(box, "type", "format"));
        if (!facts.ContainsKey("Episodes")) PageMeta.AddProperty(facts, "Episodes", Infobox.Find(box, "episodes", "episodecount"));
        if (!facts.ContainsKey("Runtime")) PageMeta.AddProperty(facts, "Runtime", Infobox.Find(box, "length", "runtime", "duration"));
        if (!facts.ContainsKey("Studio")) PageMeta.AddProperty(facts, "Studio", Infobox.Find(box, "studio", "producer", "production"));
        if (!facts.ContainsKey("Director")) PageMeta.AddProperty(facts, "Director", Infobox.Find(box, "director"));
        if (!facts.ContainsKey("Plot")) PageMeta.AddProperty(facts, "Plot", Infobox.Find(box, "description", "synopsis", "story"));
        if (!facts.ContainsKey("Genre")) PageMeta.AddProperty(facts, "Genre", Infobox.Find(box, "tags", "genres", "theme"));
    }
}

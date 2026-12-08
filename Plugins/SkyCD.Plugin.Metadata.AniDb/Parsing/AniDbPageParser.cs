using System.Collections.Generic;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.Shared.MediaMetadata;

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
        if (!facts.ContainsKey("Type")) facts.SetIfMissing("Type", Infobox.Find(box, "type", "format"));
        if (!facts.ContainsKey("Episodes")) facts.SetIfMissing("Episodes", Infobox.Find(box, "episodes", "episodecount"));
        if (!facts.ContainsKey("Runtime")) facts.SetIfMissing("Runtime", Infobox.Find(box, "length", "runtime", "duration"));
        if (!facts.ContainsKey("Studio")) facts.SetIfMissing("Studio", Infobox.Find(box, "studio", "producer", "production"));
        if (!facts.ContainsKey("Director")) facts.SetIfMissing("Director", Infobox.Find(box, "director"));
        if (!facts.ContainsKey("Plot")) facts.SetIfMissing("Plot", Infobox.Find(box, "description", "synopsis", "story"));
        if (!facts.ContainsKey("Genre")) facts.SetIfMissing("Genre", Infobox.Find(box, "tags", "genres", "theme"));
    }
}

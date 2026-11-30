using System;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.OnlineMetadata.Models;

namespace SkyCD.Presentation.MediaCache;

internal static class TaggedMediaLookup
{
    internal const string MusicSource = "musicbrainz";
    internal const string BookSource = "openlibrary";

    internal static (string Source, string Query)? Resolve(IMediaCacheStore store, CatalogDocument entry,
        string fingerprint, string? contentType)
    {
        if (entry.Type != CatalogDocumentType.File) return null;
        var isMusic = contentType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true;
        var isBook = contentType?.ToLowerInvariant() is "application/epub+zip" or "application/x-mobipocket-ebook"
            or "application/vnd.amazon.ebook" or "application/x-fictionbook+xml";
        if (!isMusic && !isBook) return null;

        var schema = isMusic ? "skycd.audio.metadata" : "skycd.ebook.metadata";
        var candidates = store.GetRecordsForEntry(entry.Id)
            .Where(record => record.State == MediaCacheRecordState.Captured &&
                record.Fingerprint == fingerprint && record.SchemaId == schema)
            .Select(record => ReadQuery(record, isMusic)).OfType<TaggedMediaQuery>().Distinct().ToArray();
        var identifiers = candidates.Where(candidate => candidate.Identifier is not null)
            .Select(candidate => candidate.Identifier).Distinct(StringComparer.Ordinal).ToArray();
        var selected = identifiers.Length switch
        {
            1 => new TaggedMediaQuery(identifiers[0], null, null),
            0 when candidates.Length == 1 => candidates[0],
            _ => null
        };
        return selected is null ? null : (isMusic ? MusicSource : BookSource, selected.Serialize());
    }

    private static TaggedMediaQuery? ReadQuery(MediaCacheRecord record, bool isMusic)
    {
        var title = CatalogDescriptionService.ReadValue(record, "Title")?.Trim();
        var creator = CatalogDescriptionService.ReadValue(record, isMusic ? "Artist" : "Authors")?.Trim();
        var identifier = isMusic
            ? ReadRecordingId(record)
            : TaggedMediaQuery.Isbn(CatalogDescriptionService.ReadValue(record, "Identifier"));
        return identifier is not null || (title is { Length: > 0 and <= 512 } && creator is { Length: > 0 and <= 512 })
            ? new TaggedMediaQuery(identifier, title, creator)
            : null;
    }

    private static string? ReadRecordingId(MediaCacheRecord record) =>
        Guid.TryParseExact(CatalogDescriptionService.ReadValue(record, "MusicBrainzRecordingId"), "D", out var id) &&
        id != Guid.Empty ? id.ToString("D") : null;
}

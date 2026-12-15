using System.Collections.Generic;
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

    internal static (string Source, string Query)? Resolve(IMediaCacheStore? store, CatalogDocument entry,
        string fingerprint, string? contentType)
    {
        if (entry.Type != CatalogDocumentType.File) return null;
        var mediaType = contentType?.ToLowerInvariant();
        var isMusic = mediaType?.StartsWith("audio/", StringComparison.Ordinal) == true;
        var isBook = mediaType is "application/epub+zip" or "application/x-mobipocket-ebook"
            or "application/vnd.amazon.ebook" or "application/x-fictionbook+xml";
        var isComic = mediaType is "application/vnd.comicbook+zip" or "application/vnd.comicbook-rar"
            or "application/vnd.comicbook" or "application/x-cbz" or "application/x-cbr" or "application/x-cb7";
        if (!isMusic && !isBook && !isComic) return null;

        if (ReadQuery(key => entry.Properties.GetValueOrDefault(key) as string, isMusic, isComic) is { } query)
        {
            return (isMusic ? MusicSource : BookSource, query.Serialize());
        }

        var schema = isMusic ? "skycd.audio.metadata" : isBook ? "skycd.ebook.metadata" : "skycd.ecomic.metadata";
        var candidates = (store?.GetRecordsForEntry(entry.Id) ?? [])
            .Where(record => record.State == MediaCacheRecordState.Captured &&
                record.Fingerprint == fingerprint && record.SchemaId == schema)
            .Select(record => ReadQuery(key => CatalogMetadataWorkflow.ReadValue(record, key), isMusic, isComic)).OfType<TaggedMediaQuery>().Distinct().ToArray();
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

    private static TaggedMediaQuery? ReadQuery(Func<string, string?> read, bool isMusic, bool isComic)
    {
        var title = read("Title")?.Trim();
        if (isComic && string.IsNullOrEmpty(title)) title = read("Series")?.Trim();
        var creator = isComic
            ? ComicCreators(read("Writer"))
            : read(isMusic ? "Artist" : "Authors")?.Trim();
        var identifier = isMusic
            ? ReadRecordingId(read("MusicBrainzRecordingId"))
            : isComic ? null : TaggedMediaQuery.Isbn(read("Identifier"));
        return identifier is not null || (title is { Length: > 0 and <= 512 } && creator is { Length: > 0 and <= 512 })
            ? new TaggedMediaQuery(identifier, title, creator)
            : null;
    }

    private static string? ComicCreators(string? writer)
    {
        var writers = writer?.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return writers is { Length: > 0 } ? string.Join("; ", writers) : null;
    }

    private static string? ReadRecordingId(string? value) =>
        Guid.TryParseExact(value, "D", out var id) &&
        id != Guid.Empty ? id.ToString("D") : null;
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

internal sealed class CatalogMetadataEnrichment(CatalogDocumentRepository repository, IMediaCacheStore store,
    TimeSpan onlineMetadataTimeout)
{
    internal async Task<OnlineMetadataRun?> GatherAsync(string entryId, string fingerprint, IOnlineMetadataService sources,
        CancellationToken cancellationToken)
    {
        var entry = repository.Get(entryId);
        if (entry is null) return null;

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var contentType = FileMimeTypeResolver.Resolve(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
        var isVideo = entry.Type == CatalogDocumentType.File &&
            contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
        var taggedLookup = sources.SourceIds.Any(source =>
            source.Equals(TaggedMediaLookup.MusicSource, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(TaggedMediaLookup.BookSource, StringComparison.OrdinalIgnoreCase))
            ? TaggedMediaLookup.Resolve(store, entry, fingerprint, contentType)
            : null;
        var hasEpisodeNumber = VideoIdentityCache.IsEpisode(entry.Name);
        var match = entry.Type == CatalogDocumentType.File
            ? await VideoIdentityCache.ResolveAsync(store, entry, fingerprint, contentType, sources,
                onlineMetadataTimeout, cancellationToken)
                .ConfigureAwait(false)
            : null;
        var language = ResolveLookupLanguage();
        var query = match?.Title ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var generalSources = new List<string>();
        var collectedProperties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in store.GetRecordsForEntry(entryId).Where(record =>
                     record.Fingerprint == fingerprint && record.State == MediaCacheRecordState.Captured &&
                     record.PluginId != MediaCacheRecord.HostPluginId &&
                     !CatalogDescriptionService.IsGeneratedDescriptionRecord(record))
                     .OrderByDescending(record => record.Priority).ThenBy(record => record.Id, StringComparer.Ordinal))
        {
            foreach (var field in record.Metadata)
            {
                if (field.GetPayload() is { } value && Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text)
                    collectedProperties.TryAdd(field.Key, text);
            }
        }

        string? sourcePath = entry.Type == CatalogDocumentType.File &&
                             entry.Properties.TryGetValue(MediaMetadataService.SourcePathPropertyKey, out var path) &&
                             path?.ToString() is { } filePath && Path.IsPathFullyQualified(filePath)
            ? filePath
            : null;
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();
        foreach (var source in sources.SourceIds)
        {
            switch (source.ToLowerInvariant())
            {
                case "anidb" when isVideo && ReadPositiveId("AniDbId") is { } aid:
                    await FetchByIdAsync(source, "AniDbId", aid).ConfigureAwait(false);
                    break;
                case "ann" when isVideo && ReadPositiveId("AnimeNewsNetworkId") is { } annId:
                    await FetchByIdAsync(source, "AnimeNewsNetworkId", annId).ConfigureAwait(false);
                    break;
                case "imdb":
                    if (CatalogImdbLookup.CreateRequest(entry, query, language, isVideo, match?.ImdbId,
                            isVideo && hasEpisodeNumber
                                ? () => VideoIdentityCache.FindNeighborSeries(store, entry, repository.GetAll())
                                : null, collectedProperties.GetValueOrDefault("ImdbId")) is { } imdbRequest)
                        await FetchSourceAsync(source, imdbRequest).ConfigureAwait(false);
                    break;
                case "wikipedia" when isVideo && !hasEpisodeNumber && match?.SeriesImdbId is null:
                    generalSources.Add(source);
                    break;
                case TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource:
                    if (taggedLookup is { } lookup && source.Equals(lookup.Source, StringComparison.OrdinalIgnoreCase))
                        await FetchSourceAsync(source, new OnlineMetadataRequest(lookup.Query, null, language))
                            .ConfigureAwait(false);
                    break;
                case VideoIdentityCache.IdentitySourceId or "anidb" or "ann" or "wikipedia" or "tvcom":
                    break;
                default:
                    generalSources.Add(source);
                    break;
            }
        }

        await FlushGeneralSourcesAsync().ConfigureAwait(false);
        return new OnlineMetadataRun(facts, results);

        int? ReadPositiveId(string key) =>
            ReadId(entry.Properties.GetValueOrDefault(key)?.ToString())
            ?? ReadId(entry.Properties.GetValueOrDefault("Scanned" + key)?.ToString())
            ?? ReadId(collectedProperties.GetValueOrDefault(key));

        static int? ReadId(string? value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

        Task FetchByIdAsync(string source, string key, int id) =>
            FetchSourceAsync(source, new OnlineMetadataRequest(query, null, language)
            {
                Properties = new Dictionary<string, string> { [key] = id.ToString(CultureInfo.InvariantCulture) }
            });

        async Task FetchSourceAsync(string source, OnlineMetadataRequest request)
        {
            await FlushGeneralSourcesAsync().ConfigureAwait(false);
            await FetchSourcesAsync([source], request).ConfigureAwait(false);
        }

        async Task FlushGeneralSourcesAsync()
        {
            if (generalSources.Count == 0) return;
            await FetchSourcesAsync(generalSources.ToArray(), new OnlineMetadataRequest(query, null, language))
                .ConfigureAwait(false);
            generalSources.Clear();
        }

        async Task FetchSourcesAsync(IReadOnlyList<string> sourceIds, OnlineMetadataRequest request)
        {
            var properties = new Dictionary<string, string>(collectedProperties, StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in request.Properties) properties[key] = value;

            using var file = sourcePath is null ? null : new OnlineMetadataFileSource(sourcePath, entry.Size);
            var input = request with
            {
                Properties = properties,
                File = file is null ? null : new OnlineMetadataFile(contentType, file),
                FilePath = sourcePath
            };
            Merge(await sources.FetchAsync(sourceIds, input, onlineMetadataTimeout, cancellationToken)
                .ConfigureAwait(false));
        }

        void Merge(OnlineMetadataRun metadata)
        {
            if (metadata.CollectedProperties is { } updated)
            {
                foreach (var key in facts.Keys.ToArray())
                {
                    if (updated.TryGetValue(key, out var value)) facts[key] = value;
                    else facts.Remove(key);
                }

                collectedProperties.Clear();
                foreach (var (key, value) in updated) collectedProperties[key] = value;
            }
            foreach (var (key, value) in metadata.Facts)
            {
                facts.TryAdd(key, value);
                if (metadata.CollectedProperties is null) collectedProperties.TryAdd(key, value);
            }
            results.AddRange(metadata.Results);
        }
    }

    private static string ResolveLookupLanguage()
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language.Length == 2 && !string.Equals(language, "iv", StringComparison.Ordinal) ? language : "en";
    }
}

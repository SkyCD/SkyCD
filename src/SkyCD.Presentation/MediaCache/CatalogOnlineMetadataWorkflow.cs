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

internal sealed class CatalogOnlineMetadataWorkflow(
    CatalogDocumentRepository repository,
    IMediaCacheStore store,
    IOnlineMetadataService sources,
    TimeSpan timeout)
{
    /// <summary>
    /// Queries applicable enabled sources and stores the merged facts before generation, so the
    /// generator sees them as context parts and description templates can render them from the cache afterwards.
    /// </summary>
    internal async Task<DescriptionContext> CaptureAsync(CatalogDescriptionService descriptions,
        string entryId, DescriptionContext context, bool attachOriginalFile,
        DescriptionContextOptions options, CancellationToken cancellationToken, bool fillMissingData)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return context;
        }

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var contentType = FileMimeTypeResolver.Resolve(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
        // Enrichment providers get the catalog file context without access to the user's file bytes.
        var catalogFile = entry.Type == CatalogDocumentType.File
            ? new OnlineMetadataFile(contentType, new CatalogMetadataSource(entry.Size))
            : null;
        var taggedLookup = sources.SourceIds.Any(source =>
            source.Equals(TaggedMediaLookup.MusicSource, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(TaggedMediaLookup.BookSource, StringComparison.OrdinalIgnoreCase))
            ? TaggedMediaLookup.Resolve(store, entry, context.SourceFingerprint, contentType)
            : null;
        var hasEpisodeNumber = VideoIdentityCache.IsEpisode(entry.Name);
        var match = await VideoIdentityCache.ResolveAsync(store, entry, context.SourceFingerprint, contentType,
            sources, timeout, cancellationToken).ConfigureAwait(false);
        var imdbId = match?.ImdbId ?? ReadPositiveId("ImdbId") ?? (hasEpisodeNumber
            ? VideoIdentityCache.FindNeighborSeries(store, entry, contentType, repository.GetAll())
            : null);
        var language = ResolveLookupLanguage();
        var query = match?.Title ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var generalSources = new List<string>();
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();
        foreach (var source in sources.SourceIds)
        {
            switch (source.ToLowerInvariant())
            {
                case "anidb" when ReadPositiveId("AniDbId") is { } aid:
                    await FetchDirectAsync(source, $"https://anidb.net/anime/{aid}").ConfigureAwait(false);
                    break;
                case "ann" when ReadPositiveId("AnimeNewsNetworkId") is { } annId:
                    await FetchDirectAsync(source, $"https://www.animenewsnetwork.com/encyclopedia/anime.php?id={annId}")
                        .ConfigureAwait(false);
                    break;
                case "imdb" when imdbId is not null:
                    await FetchDirectAsync(source,
                        $"https://www.imdb.com/title/tt{imdbId.Value.ToString("D7", CultureInfo.InvariantCulture)}/")
                        .ConfigureAwait(false);
                    break;
                case "wikipedia" when !hasEpisodeNumber && match?.SeriesImdbId is null:
                    generalSources.Add(source);
                    break;
                case TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource:
                    if (taggedLookup is { } lookup && source.Equals(lookup.Source, StringComparison.OrdinalIgnoreCase))
                        await FetchSourceAsync(source, new OnlineMetadataRequest(lookup.Query, null, language))
                            .ConfigureAwait(false);
                    break;
                case VideoIdentityCache.IdentitySourceId or "anidb" or "ann" or "imdb" or "wikipedia" or "tvcom":
                    break;
                default:
                    generalSources.Add(source);
                    break;
            }
        }

        await FlushGeneralSourcesAsync().ConfigureAwait(false);
        var run = new OnlineMetadataRun(facts, results);
        descriptions.SaveOnlineMetadata(entryId, context.SourceFingerprint, run, DateTimeOffset.UtcNow, preserveMissingFacts: fillMissingData);
        return attachOriginalFile
            ? descriptions.BuildOriginal(entryId, options)
            : descriptions.Build(entryId, options);

        int? ReadPositiveId(string key) => ReadId(key) ?? ReadId("Scanned" + key);

        int? ReadId(string key) => entry.Properties.TryGetValue(key, out var value) &&
            int.TryParse(value?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? id : null;

        Task FetchDirectAsync(string source, string url) =>
            FetchSourceAsync(source, new OnlineMetadataRequest(null, url, language));

        async Task FetchSourceAsync(string source, OnlineMetadataRequest request)
        {
            await FlushGeneralSourcesAsync().ConfigureAwait(false);
            Merge(await sources.FetchAsync([source], request with { File = catalogFile },
                timeout, cancellationToken).ConfigureAwait(false));
        }

        async Task FlushGeneralSourcesAsync()
        {
            if (generalSources.Count == 0) return;
            var request = new OnlineMetadataRequest(query, null, language) { File = catalogFile };
            Merge(await sources.FetchAsync(generalSources.ToArray(), request, timeout, cancellationToken)
                .ConfigureAwait(false));
            generalSources.Clear();
        }

        void Merge(OnlineMetadataRun metadata)
        {
            foreach (var (key, value) in metadata.Facts) facts.TryAdd(key, value);
            results.AddRange(metadata.Results);
        }
    }

    private static string ResolveLookupLanguage()
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language.Length == 2 && !string.Equals(language, "iv", StringComparison.Ordinal) ? language : "en";
    }

    private sealed class CatalogMetadataSource(long length) : IMediaSource
    {
        public long Length => length;
        public long RemainingReadBytes => 0;

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ReadOnlyMemory<byte>.Empty);
        }
    }
}

using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Sources;

internal static class OpenSubtitlesVideoLookup
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    internal static async Task<VideoMatch?> FindAsync(string? hash, string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || hash is not { Length: 16 } ||
            !ulong.TryParse(hash, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _))
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.opensubtitles.com/api/v1/subtitles?moviehash={hash}");
        if (!request.Headers.TryAddWithoutValidation("Api-Key", key.Trim())) return null;
        request.Headers.UserAgent.ParseAdd("SkyCD/3.0");

        try
        {
            using var response = await Client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return ReadMatch(json.RootElement);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static VideoMatch? ReadMatch(JsonElement document)
    {
        if (document.ValueKind != JsonValueKind.Object ||
            !document.TryGetProperty("data", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        VideoMatch? match = null;
        (int ImdbId, int? SeriesImdbId)? confirmedIdentity = null;
        foreach (var result in results.EnumerateArray())
        {
            if (result.ValueKind != JsonValueKind.Object ||
                !result.TryGetProperty("attributes", out var attributes) || attributes.ValueKind != JsonValueKind.Object ||
                !attributes.TryGetProperty("moviehash_match", out var confirmed) || confirmed.ValueKind != JsonValueKind.True ||
                !attributes.TryGetProperty("feature_details", out var feature) || feature.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = PositiveId(feature, "imdb_id");
            var parentId = PositiveId(feature, "parent_imdb_id");
            if (id is null) continue;
            var identity = (id.Value, parentId);
            if (confirmedIdentity is { } previous && previous != identity) return null;
            confirmedIdentity = identity;

            string? title;
            try
            {
                title = Text(feature, parentId is null ? "title" : "parent_title");
            }
            catch (InvalidOperationException)
            {
                // JsonDocument defers decoding escaped string values until GetString is called.
                return null;
            }

            if (!string.IsNullOrWhiteSpace(title))
            {
                match ??= new VideoMatch(id.Value, parentId, title, PositiveId(feature, "year"));
            }
        }

        return match;
    }

    private static int? PositiveId(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var id) && id > 0 ? id : null;

    private static string? Text(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    internal sealed record VideoMatch(int ImdbId, int? SeriesImdbId, string Title, int? Year);
}

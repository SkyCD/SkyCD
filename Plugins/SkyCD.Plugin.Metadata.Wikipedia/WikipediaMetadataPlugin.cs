using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.Wikipedia.Parsing;

namespace SkyCD.Plugin.Metadata.Wikipedia;

/// <summary>
/// Looks media entries up on Wikipedia through its public JSON APIs, which avoid HTML scraping entirely. A
/// direct <c>/wiki/Title</c> URL is resolved to the REST summary; otherwise the action API looks the title up
/// (following redirects) and returns a plain-text lead section. Only JSON is consumed, so parsing is stable.
/// </summary>
public sealed class WikipediaMetadataPlugin : IMetadataGatherer
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "wikipedia";

    private static readonly string[] Hosts = ["wikipedia.org"];

    private static readonly Regex EpisodeFileName = new(
        @"^.+?[ ._-]+(?:S\d{1,3}E\d{1,4}|\d{1,3}x\d{1,4})(?:$|[ ._-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly IHttpClient http;

    public WikipediaMetadataPlugin(IHttpClient http) =>
        this.http = http ?? throw new ArgumentNullException(nameof(http));

    public string SourceId => SourceIdValue;

    public string DisplayName => "Wikipedia";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(MetadataTarget target, IDictionary<string, string>? properties = null)
    {
        var language = properties?.TryGetValue("Language", out var requestedLanguage) == true
            ? requestedLanguage.Trim().ToLowerInvariant()
            : "en";
        if (language.Length == 0 || !language.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
            language = "en";
        if (target.Kind == MetadataTargetKind.Url && MetadataTarget.MatchesHost(target.Value, Hosts))
        {
            var article = new Uri(target.Value, UriKind.Absolute);
            var title = WikipediaTitleFromPath(article.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(title))
            {
                var edition = article.Host.Split('.') switch
                {
                    [var code, "m", "wikipedia", "org"] => code,
                    [var code, "wikipedia", "org"] when code is not ("www" or "m") => code,
                    _ => language
                };
                return $"https://{edition}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title)}";
            }
        }
        if (properties?.TryGetValue("FileName", out var fileName) == true &&
            (EpisodeFileName.IsMatch(fileName) || properties.ContainsKey("SeriesImdbId")))
        {
            return null;
        }

        var query = ReadQuery(target, properties);
        if (!string.IsNullOrWhiteSpace(query) && !query.Contains('|'))
            return $"https://{language}.wikipedia.org/w/api.php?action=query&format=json&redirects=1" +
                   $"&prop=extracts|pageimages|pageprops&ppprop=disambiguation&exintro&explaintext&piprop=thumbnail&pithumbsize=640&titles={Uri.EscapeDataString(query.Trim())}";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => WikipediaPageParser.Parse(body, facts);

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!properties.TryGetValue("ContentType", out var value) ||
            !MediaTypeHeaderValue.TryParse(value, out var contentType) ||
            contentType.MediaType is not { } mediaType ||
            !mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
            mediaType.AsSpan("video/".Length).Contains('*'))
        {
            return MetadataGatheringResult.Failure(SourceId, null,
                "the source requires a video file with a resolved MIME type");
        }

        var url = ResolveUrl(target, properties);
        if (url is null)
            return MetadataGatheringResult.Failure(SourceId, null, ReadQuery(target, properties)?.Contains('|') == true
                ? "provide a single Wikipedia article title"
                : "the source cannot serve this request");

        try
        {
            var body = await http.GetStringAsync(new Uri(url), cancellationToken, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Parse(body, facts);
            return facts.Count == 0
                ? MetadataGatheringResult.Failure(SourceId, url, "no unambiguous Wikipedia article supplied metadata")
                : MetadataGatheringResult.Success(SourceId, url, facts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MetadataGatheringResult.Failure(SourceId, url, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    private static string? ReadQuery(MetadataTarget target, IDictionary<string, string>? properties) =>
        target.Kind == MetadataTargetKind.Text ? target.Value
            : properties?.TryGetValue("Query", out var query) == true ? query : null;

    private static string WikipediaTitleFromPath(string path)
    {
        var marker = "/wiki/";
        var index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return string.Empty;
        var tail = path[(index + marker.Length)..];
        var hash = tail.IndexOf('#');
        if (hash >= 0) tail = tail[..hash];
        return Uri.UnescapeDataString(tail.Replace('_', ' ')).Trim();
    }
}

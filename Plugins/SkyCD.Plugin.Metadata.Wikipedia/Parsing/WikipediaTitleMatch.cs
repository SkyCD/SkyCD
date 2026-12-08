using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SkyCD.Plugin.Metadata.Wikipedia.Parsing;

internal static class WikipediaTitleMatch
{
    private const string Film = @"(?:anime )?(?:film|movie)";
    private const string Series = @"(?:(?:anime (?:television |TV |web )?|(?:television|TV|web|animated) )series|miniseries)";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex Qualifier = new(
        $@" \((?:[\w-]+ )*(?<type>{Film}|{Series}|anime)\)$", Options);
    private static readonly Regex WorkDescription = new(
        $@"^(?<subject>[^\r\n]+?) (?:is|was) (?:a|an|the) (?<description>[^.!?;\r\n]{{0,150}}?)\b(?<type>{Film}|{Series}|anime)\b", Options);
    private static readonly Regex IndirectDescription = new(
        @"\b(?:about|adapted|based|became|inspired|into|like|without|non|not|novel|book|manga|game|song|album|franchise|character|episode)\b", Options);
    private static readonly Regex NonWorkSuffix = new(
        @"^ (?:festival|franchise|series|genre|award|studio|company|channel|network|soundtrack|character)\b", Options);
    private static readonly Regex AnimeDescription = new(@"\banime\b|\bJapanese\b.*\banimated\b", Options);
    private static readonly Regex Parenthetical = new(@" \([^()]*\)$", Options);
    private static readonly Regex Whitespace = new(@"\s+", Options);
    private static readonly Regex GenreWords = new(
        @"\b(?:science[ -]fiction|sci[ -]fi|rom[ -]?com|romance|romantic|action|adventure|biograph(?:y|ical)|biopic|comed(?:y|ic)|crime|documentary|drama(?:tic)?|family|fantasy|history|historical|horror|musical|mystery|sport[s]?|superhero|thriller|war|western)\b", Options);

    internal static HashSet<string> ReadGenres(IDictionary<string, string> properties) =>
        properties.TryGetValue("Genre", out var genre) ? ExtractGenres(genre) : [];

    internal static bool Matches(string query, string title, string lead, HashSet<string> genres,
        IDictionary<string, string> properties)
    {
        query = NormalizeTitle(query);
        title = NormalizeTitle(title);
        var qualifier = Qualifier.Match(title);
        var baseTitle = qualifier.Success ? title[..qualifier.Index] : title;
        if (!Same(query, title) && !Same(query, baseTitle)) return false;

        var work = WorkDescription.Match(lead.TrimStart());
        if (!work.Success) return false;
        var subject = NormalizeTitle(work.Groups["subject"].Value);
        if (!Same(subject, baseTitle) && !Same(subject, title) &&
            !Same(Parenthetical.Replace(subject, ""), baseTitle)) return false;

        var description = work.Groups["description"].Value;
        var type = work.Groups["type"].Value;
        if (IndirectDescription.IsMatch(description) || NonWorkSuffix.IsMatch(lead.TrimStart().AsSpan(work.Length)))
            return false;

        var actualType = Classify(type);
        var qualifiedType = Classify(qualifier.Groups["type"].Value);
        var expectedType = properties.TryGetValue("Type", out var catalogType) ? Classify(catalogType) : WorkType.Unknown;
        if ((qualifiedType is WorkType.Film or WorkType.Series && qualifiedType != actualType) ||
            (expectedType is WorkType.Film or WorkType.Series && expectedType != actualType)) return false;

        var animeExpected = AnimeDescription.IsMatch(qualifier.Value) || expectedType == WorkType.Anime ||
            properties.ContainsKey("AniDbId") || properties.ContainsKey("AnimeNewsNetworkId");
        if (animeExpected && !AnimeDescription.IsMatch(description + type)) return false;

        var articleGenres = ExtractGenres(description);
        if (!genres.Overlaps(articleGenres)) return false;

        // A shared drama label does not resolve conflicting, more specific genre evidence.
        return genres.Count == 1 || articleGenres.Count == 1 ||
            genres.Any(genre => genre != "drama" && articleGenres.Contains(genre));
    }

    private static HashSet<string> ExtractGenres(string text)
    {
        var genres = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in GenreWords.Matches(text))
        {
            var word = match.Value.ToLowerInvariant();
            switch (word)
            {
                case "romcom":
                case "rom-com":
                case "rom com":
                    genres.Add("romance");
                    genres.Add("comedy");
                    break;
                default:
                    genres.Add(word switch
                    {
                        "sci-fi" or "sci fi" or "science-fiction" => "science fiction",
                        "romantic" => "romance",
                        "biopic" or "biographical" => "biography",
                        "comedic" => "comedy",
                        "dramatic" => "drama",
                        "historical" => "history",
                        "sport" => "sports",
                        _ => word
                    });
                    break;
            }
        }
        return genres;
    }

    private static WorkType Classify(string value) => value.Trim().ToLowerInvariant() switch
    {
        "film" or "movie" or "tvmovie" or "anime film" or "anime movie" => WorkType.Film,
        "television series" or "tv series" or "tvseries" or "tvminiseries" or "series" or "web series" or "miniseries" or
            "anime series" or "anime television series" or "anime tv series" or "anime web series" or "animated series" => WorkType.Series,
        "anime" => WorkType.Anime,
        _ => WorkType.Unknown
    };

    private static string NormalizeTitle(string title) => Whitespace.Replace(title.Replace('_', ' ').Trim(), " ");

    private static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private enum WorkType
    {
        Unknown,
        Film,
        Series,
        Anime
    }
}

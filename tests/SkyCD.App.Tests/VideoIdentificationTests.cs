using System.Text.Json;
using SkyCD.Presentation.MediaCache;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class VideoIdentificationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HashMatch_IgnoresSearchFallbackButRejectsConflictingHashHits(bool conflictingHit)
    {
        var secondConfirmation = conflictingHit ? "true" : "false";
        using var response = JsonDocument.Parse($$"""
            {
              "data": [
                { "attributes": { "moviehash_match": true, "feature_details":
                  { "imdb_id": 665202, "parent_imdb_id": 386676, "parent_title": "The Office" } } },
                { "attributes": { "moviehash_match": {{secondConfirmation}}, "feature_details":
                  { "imdb_id": 667577, "parent_imdb_id": 290978, "parent_title": "The Office" } } }
              ]
            }
            """);

        var match = OpenSubtitlesVideoLookup.ReadMatch(response.RootElement);

        if (conflictingHit)
        {
            Assert.Null(match);
        }
        else
        {
            Assert.NotNull(match);
            Assert.Equal(665202, match.ImdbId);
            Assert.Equal(386676, match.SeriesImdbId);
        }
    }
}

using System.Text.Json;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Metadata.OpenSubtitles;
using SkyCD.Plugin.Metadata.OpenSubtitles.Sources;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class VideoIdentificationTests
{
    [Fact]
    public void PluginDiscovery_ExposesConfigurationAndIdentityPriority()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(OpenSubtitlesMetadataPlugin).Assembly);
        Assert.NotNull(plugin);
        Assert.Equal("skycd.metadata-opensubtitles", plugin.Id);
        var source = Assert.IsType<OpenSubtitlesMetadataPlugin>(
            Assert.Single(plugin.Capabilities, capability => capability is IPluginConfigurationCapability));
        Assert.Single(source.Configurations);
        Assert.Equal(100, new OnlineMetadataProvider(plugin.Id, plugin.Version.ToString(), source).Priority);
    }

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

    [Theory]
    [InlineData(false, @"\uD800", null)]
    [InlineData(true, @"\uDC00", null)]
    [InlineData(false, @"Fixture \uD83C\uDFAC", "Fixture 🎬")]
    [InlineData(true, @"Fixture \uD83C\uDFAC", "Fixture 🎬")]
    public void HashMatch_ValidatesUnicodeInTheSelectedTitle(bool isEpisode, string titleJson, string? expected)
    {
        var titleField = isEpisode ? "\"parent_imdb_id\": 4321, \"parent_title\"" : "\"title\"";
        using var response = JsonDocument.Parse($$"""
            {
              "data": [
                { "attributes": { "moviehash_match": true, "feature_details":
                  { "imdb_id": 1234, {{titleField}}: "{{titleJson}}" } } }
              ]
            }
            """);

        var match = OpenSubtitlesVideoLookup.ReadMatch(response.RootElement);

        if (expected is null)
        {
            Assert.Null(match);
        }
        else
        {
            Assert.NotNull(match);
            Assert.Equal(1234, match.ImdbId);
            Assert.Equal(expected, match.Title);
        }
    }

    [Theory]
    [InlineData(667577, 290978, false, false)]
    [InlineData(667577, 290978, true, false)]
    [InlineData(665202, 290978, false, false)]
    [InlineData(665202, 386676, false, true)]
    [InlineData(665202, 386676, true, true)]
    public void HashMatch_ConsidersIdsFromRowsWithoutTitles(
        int episodeId, int seriesId, bool untitledFirst, bool accepted)
    {
        const string complete =
            """{"attributes":{"moviehash_match":true,"feature_details":{"imdb_id":665202,"parent_imdb_id":386676,"parent_title":"The Office"}}}""";
        var untitled = $$"""
            {
              "attributes": {
                "moviehash_match": true,
                "feature_details": { "imdb_id": {{episodeId}}, "parent_imdb_id": {{seriesId}} }
              }
            }
            """;
        var rows = untitledFirst ? $"{untitled},{complete}" : $"{complete},{untitled}";
        using var response = JsonDocument.Parse($$"""{"data":[{{rows}}]}""");

        var match = OpenSubtitlesVideoLookup.ReadMatch(response.RootElement);

        if (accepted)
        {
            Assert.NotNull(match);
            Assert.Equal(665202, match.ImdbId);
            Assert.Equal(386676, match.SeriesImdbId);
            Assert.Equal("The Office", match.Title);
        }
        else
        {
            Assert.Null(match);
        }
    }
}

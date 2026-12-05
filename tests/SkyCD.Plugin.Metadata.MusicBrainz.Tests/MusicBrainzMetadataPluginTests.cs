using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Localization;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Metadata.MusicBrainz.Tests;

public sealed class MusicBrainzMetadataPluginTests
{
    [Fact]
    public async Task UsesTheRecordingIdWhenTheAudioScanCapturedIt()
    {
        var fetcher = new StubFetcher("""
            {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411","title":"Song","artist-credit":[{"name":"Artist"}]}
            """);
        var provider = new MusicBrainzMetadataPlugin(fetcher);

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Identifier":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411"}""", null, "en"), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Contains("/ws/2/recording/0ce981c5-d332-43d9-91d5-9e3d6d1c9411?inc=artist-credits",
            Assert.Single(fetcher.Requested));
        Assert.Equal("Song", result.Facts["Title"]);
        Assert.Equal("0ce981c5-d332-43d9-91d5-9e3d6d1c9411", result.Facts["MusicBrainzRecordingId"]);
    }

    [Fact]
    public async Task MusicBrainzUsesTheNestedArtistNameWhenTheCreditHasNoName()
    {
        var provider = new MusicBrainzMetadataPlugin(new StubFetcher("""
            {"count":1,"recordings":[
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411","title":"Song","artist-credit":[{"artist":{"name":"Artist"}}]}
            ]}
            """));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Title":"Song","Creator":"Artist"}""", null, "en"), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Artist", result.Facts["Artist"]);
    }

    [Fact]
    public async Task MusicBrainzRejectsTwoExactRecordings()
    {
        var provider = new MusicBrainzMetadataPlugin(new StubFetcher("""
            {"count":2,"recordings":[
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411","title":"Song","artist-credit":[{"name":"Artist"}]},
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9422","title":"Song","artist-credit":[{"name":"Artist"}]}
            ]}
            """));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Title":"Song","Creator":"Artist"}""", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"Title":"Song"}""")]
    [InlineData("""{"Creator":"Artist"}""")]
    public async Task SkipsWithoutScannerMetadataAndMakesNoRequest(string query)
    {
        var fetcher = new StubFetcher("""{"count":0,"recordings":[]}""");

        var result = await new MusicBrainzMetadataPlugin(fetcher).FetchAsync(
            new OnlineMetadataRequest(query, null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(fetcher.Requested);
    }

    [Fact]
    public void IsDiscoveredAsAnAudioDependentReplacement()
    {
        var assembly = typeof(MusicBrainzMetadataPlugin).Assembly;
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(assembly);

        Assert.Equal("skycd.metadata-musicbrainz", plugin.Id);
        Assert.Equal(["SkyCD.Plugin.Metadata.Audio"], plugin.RequiredPluginIds);
        Assert.Equal(["skycd.metadata-media-lookup"], plugin.ReplacedPluginIds);
        Assert.Equal("50", Metadata(assembly, "SkyCD.Metadata.Priority"));
        Assert.False(plugin.ToDocument().IsEnabled);
        var capability = Assert.IsType<MusicBrainzMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
        Assert.Equal("musicbrainz", capability.SourceId);
        Assert.Contains("musicbrainz.org", capability.KnownHosts);
    }

    [Fact]
    public void ExplainsItsMediaMetadataAndNetworkUseInBothLanguages()
    {
        var plugin = Assert.IsType<MusicBrainzMetadataPlugin>(
            new DiscoveredPluginFactory().BuildFromAssembly(typeof(MusicBrainzMetadataPlugin).Assembly)
                .Capabilities.OfType<IPluginConfigurationCapability>().Single());

        Assert.Equal(["musicbrainz"], plugin.Configurations.Select(static page => page.ConfigurationId));
        Assert.Contains("ui.NetworkUse", plugin.GetTranslations()["en"]);
        Assert.Contains("ui.NetworkUse", plugin.GetTranslations()["lt"]);
        Assert.IsAssignableFrom<ILocalizationPluginCapability>(plugin);
    }

    private static string? Metadata(Assembly assembly, string key) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value;
}

using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class MediaExtensionManagerLookupTests
{
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(15);

    private sealed class StubSource : IMetadataGatherer
    {
        private readonly Func<IDictionary<string, object>, MetadataGatheringInput, CancellationToken, Task<MetadataGatheringResult>> fetch;

        public StubSource(string sourceId,
            Func<IDictionary<string, object>, MetadataGatheringInput, CancellationToken, Task<MetadataGatheringResult>> fetch,
            params string[] knownHosts)
        {
            SourceId = sourceId;
            this.fetch = fetch;
            KnownHosts = knownHosts;
        }

        public string SourceId { get; }

        public string DisplayName => SourceId;

        public bool IsOptIn { get; init; }

        public IReadOnlyList<string> KnownHosts { get; }

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            using var input = new MetadataGatheringInput();
            return await GatherAsync(target, properties, input, cancellationToken);
        }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken) => fetch(properties, input, cancellationToken);
    }

    private static MediaProvider Provider(string pluginId, IMetadataGatherer capability) =>
        new(pluginId, "1.0.0", capability);

    private static StubSource Succeeds(string sourceId, string? url, string key, string value) =>
        new(sourceId, (properties, _, _) =>
        {
            properties[key] = value;
            return Task.FromResult(MetadataGatheringResult.Success(sourceId, url));
        });

    private static MetadataTarget Target() => MetadataTarget.Url("https://example.test/1");

    [Fact]
    public void SourceIdsAreOrderedByPlugin()
    {
        var manager = new MediaExtensionManager(
        [
            Provider("b", Succeeds("b", null, "Title", "B")),
            Provider("a", new StubSource("a", (_, _, _) => Task.FromResult(MetadataGatheringResult.Skip("a")),
                "imdb.com", "wikipedia.org")),
            Provider("c", new StubSource("c", (_, _, _) => Task.FromResult(MetadataGatheringResult.Skip("c")),
                "imdb.com"))
        ]);

        Assert.Equal(["a", "b", "c"], manager.SourceIds);
    }

    [Fact]
    public async Task OptInSourceRequiresExplicitSelection()
    {
        var optIn = new StubSource("opt-in", (properties, _, _) =>
        {
            properties["Description"] = "Generated";
            return Task.FromResult(MetadataGatheringResult.Success("opt-in"));
        })
        {
            IsOptIn = true
        };
        var manager = new MediaExtensionManager(
        [
            Provider("first", Succeeds("standard", null, "Title", "Example")),
            Provider("second", optIn)
        ]);

        Assert.Equal(["standard"], manager.SourceIds);

        var run = await manager.FetchAsync(["opt-in"], Target(), "en", new Dictionary<string, string>(),
            LookupTimeout, CancellationToken.None);

        Assert.Equal("Generated", run.Facts["Description"]);
    }

    [Fact]
    public async Task EarlierSourceWinsWhenBothSetTheSameFact()
    {
        var manager = new MediaExtensionManager(
        [
            Provider("b", Succeeds("b", "https://b.test/1", "Title", "From B")),
            Provider("a", Succeeds("a", "https://a.test/1", "Title", "From A"))
        ]);

        var run = await manager.FetchAsync(["a", "b"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Equal("From A", run.Facts["Title"]);
        Assert.Collection(run.Results,
            result => Assert.Equal("a", result.SourceId),
            result => Assert.Equal("b", result.SourceId));
    }

    [Fact]
    public async Task HigherPrioritySourcePassesItsFactsAndTheFileToTheNextSource()
    {
        using var stream = new MemoryStream();
        using var file = new MetadataGatheringInput(stream) { MimeType = "video/mp4" };
        var first = Provider("first", Succeeds("first", null, "ImdbId", "tt0133093")) with { PriorityOverride = 100 };
        var next = Provider("next", new StubSource("next", (properties, input, _) =>
        {
            Assert.Same(stream, input.Stream);
            Assert.Equal("video/mp4", properties[KnownPropertyKeys.MimeType]);
            Assert.Equal("tt0133093", properties!["ImdbId"]);
            properties["Title"] = "The Matrix";
            return Task.FromResult(MetadataGatheringResult.Success("next"));
        }));
        var manager = new MediaExtensionManager([next, first]);

        var run = await manager.FetchAsync(["next", "first"], Target(), "en", new Dictionary<string, string>(),
            LookupTimeout, CancellationToken.None, file);

        Assert.Equal(2, run.Results.Count);
        Assert.Equal("The Matrix", run.Facts["Title"]);
    }

    [Fact]
    public async Task ProviderOutputContainsOnlyItsOwnSurvivingWrites()
    {
        var initial = new Dictionary<string, string>();
        initial["Inherited"] = "untouched";
        initial["Confirmed"] = "same value";
        var provider = new StubSource("provider", (properties, _, _) =>
        {
            Assert.Equal("untouched", properties["Inherited"]);
            Assert.Equal("en", properties["Language"]);
            properties["Confirmed"] = properties["Confirmed"];
            properties["Removed"] = "temporary";
            properties.Remove("Removed");
            return Task.FromResult(MetadataGatheringResult.Success("provider"));
        });
        var manager = new MediaExtensionManager([Provider("provider", provider)]);

        var run = await manager.FetchAsync(["provider"], Target(), "en", initial, LookupTimeout, CancellationToken.None);

        Assert.Single(run.Results);
        Assert.Collection(run.Facts, fact =>
        {
            Assert.Equal("Confirmed", fact.Key);
            Assert.Equal("same value", fact.Value);
        });
    }

    [Fact]
    public async Task GatheringRulesApplyAcrossProviderSnapshots()
    {
        var first = new StubSource("first", (properties, _, _) =>
        {
            properties[KnownPropertyKeys.Comment] = "short";
            properties[KnownPropertyKeys.Tags] = "Archive; photos";
            properties[KnownPropertyKeys.Rating] = 0;
            properties[KnownPropertyKeys.Rating] = 2;
            properties["Count"] = 0L;
            return Task.FromResult(MetadataGatheringResult.Success("first"));
        });
        var next = new StubSource("next", (properties, _, _) =>
        {
            properties[KnownPropertyKeys.Comment] = " longer\0 text ";
            properties[KnownPropertyKeys.Comment] = " ";
            properties[KnownPropertyKeys.Tags] = "PHOTOS, video";
            properties[KnownPropertyKeys.Rating] = 5L;
            properties["Count"] = 10L;
            return Task.FromResult(MetadataGatheringResult.Success("next"));
        });
        var manager = new MediaExtensionManager([Provider("first", first), Provider("next", next)]);

        var run = await manager.FetchAsync(["first", "next"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Equal(2, run.Results.Count);
        Assert.NotNull(run.CollectedProperties);
        Assert.Equal("longer text", run.CollectedProperties[KnownPropertyKeys.Comment]);
        Assert.Equal("Archive; photos; video", run.CollectedProperties[KnownPropertyKeys.Tags]);
        Assert.Equal("2", run.CollectedProperties[KnownPropertyKeys.Rating]);
        Assert.Equal("0", run.CollectedProperties["Count"]);
    }

    [Fact]
    public async Task PublishedPropertiesCarryForwardWhenProviderThrows()
    {
        var initial = new Dictionary<string, string>();
        initial["Obsolete"] = "old";
        var first = Provider("first", new StubSource("first", (properties, _, _) =>
        {
            properties.Remove("Obsolete");
            properties["ImdbId"] = "tt0133093";
            properties["Title"] = "The Matrix";
            return Task.FromResult(MetadataGatheringResult.Success("first"));
        })) with
        {
            PriorityOverride = 20
        };
        var failed = Provider("failed", new StubSource("failed", (properties, _, _) =>
        {
            properties["Director"] = "The Wachowskis";
            throw new HttpRequestException("Lookup failed after publishing the director.");
        })) with
        {
            PriorityOverride = 10
        };
        var last = Provider("last", new StubSource("last", (properties, _, _) =>
        {
            Assert.False(properties.ContainsKey("Obsolete"));
            Assert.Equal("tt0133093", properties["ImdbId"]);
            Assert.Equal("The Wachowskis", properties["Director"]);
            properties["Year"] = "1999";
            return Task.FromResult(MetadataGatheringResult.Success("last"));
        }));
        var manager = new MediaExtensionManager([last, failed, first]);

        var run = await manager.FetchAsync(["last", "failed", "first"], Target(), "en", initial, LookupTimeout, CancellationToken.None);

        Assert.Equal(["first", "last"], run.Results.Select(result => result.SourceId));
        Assert.Equal("The Wachowskis", run.Facts["Director"]);
        Assert.Equal("The Wachowskis", run.CollectedProperties!["Director"]);
        Assert.Equal("tt0133093", run.CollectedProperties["ImdbId"]);
        Assert.False(run.CollectedProperties.ContainsKey("Obsolete"));
        Assert.Equal("old", initial["Obsolete"]);
    }

    [Fact]
    public async Task HigherPriorityRunsFirstRegardlessOfRequestedOrder()
    {
        var metadata = Provider("other", Succeeds("other", null, "Title", "Other title"));
        var identity = Provider("preferred", Succeeds("preferred", null, "Title", "Preferred title")) with
        {
            PriorityOverride = 100
        };
        var manager = new MediaExtensionManager([metadata, identity]);
        var run = await manager.FetchAsync(["other", "preferred"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Equal(["preferred", "other"], manager.SourceIds);
        Assert.Equal(["preferred", "other"], run.Results.Select(result => result.SourceId));
    }

    [Fact]
    public async Task AFailingSourceDoesNotBlockTheOthers()
    {
        var bad = new StubSource("bad", (_, _, _) => throw new HttpRequestException("boom"));
        var manager = new MediaExtensionManager(
        [
            Provider("a", bad),
            Provider("b", Succeeds("good", "https://good.test/1", "Title", "Good"))
        ]);

        var run = await manager.FetchAsync(["bad", "good"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Equal("Good", run.Facts["Title"]);
        Assert.Equal("good", Assert.Single(run.Results).SourceId);
    }

    [Fact]
    public async Task ASlowSourceTimesOutWithoutBlockingTheOthers()
    {
        var slow = new StubSource("slow", async (_, _, token) =>
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);
            return MetadataGatheringResult.Success("slow");
        });
        var manager = new MediaExtensionManager(
        [
            Provider("a", slow),
            Provider("b", Succeeds("good", "https://good.test/1", "Title", "Good"))
        ]);

        var run = await manager.FetchAsync(["slow", "good"], Target(), "en", new Dictionary<string, string>(), TimeSpan.FromMilliseconds(50),
            CancellationToken.None);

        Assert.Equal("Good", run.Facts["Title"]);
        Assert.Equal("good", Assert.Single(run.Results).SourceId);
    }

    [Fact]
    public async Task TimedOutProviderDiscardsEarlierWritesAndRejectsLateWrites()
    {
        var nextProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rejected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new StubSource("slow", async (properties, _, _) =>
        {
            properties["Partial"] = "discarded";
            await nextProvider.Task;
            var failure = Record.Exception(() => properties["Late"] = "discarded");
            rejected.SetResult(failure is OperationCanceledException or ObjectDisposedException);
            return MetadataGatheringResult.Success("slow");
        });
        var next = new StubSource("next", async (properties, _, _) =>
        {
            nextProvider.SetResult();
            Assert.True(await rejected.Task.WaitAsync(LookupTimeout));
            Assert.False(properties.ContainsKey("Partial"));
            Assert.False(properties.ContainsKey("Late"));
            return MetadataGatheringResult.Success("next");
        });
        var manager = new MediaExtensionManager([Provider("a", slow), Provider("b", next)]);

        var run = await manager.FetchAsync(["slow", "next"], Target(), "en", new Dictionary<string, string>(), TimeSpan.FromSeconds(1),
            CancellationToken.None);

        Assert.Equal("next", Assert.Single(run.Results).SourceId);
        Assert.False(run.Facts.ContainsKey("Partial"));
        Assert.False(run.CollectedProperties!.ContainsKey("Partial"));
    }

    [Fact]
    public async Task SourcesAreProcessedInTheRequestedOrderOnly()
    {
        var seen = new List<string>();
        var manager = new MediaExtensionManager(
        [
            Provider("a", new StubSource("a", (_, _, _) => { seen.Add("a"); return Task.FromResult(MetadataGatheringResult.Skip("a")); })),
            Provider("b", new StubSource("b", (_, _, _) => { seen.Add("b"); return Task.FromResult(MetadataGatheringResult.Skip("b")); }))
        ]);

        await manager.FetchAsync(["b", "a"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Equal(["b", "a"], seen);
    }

    [Fact]
    public async Task UnknownSourceIdIsSkippedWithoutFetching()
    {
        var fetched = false;
        var manager = new MediaExtensionManager(
        [
            Provider("a", new StubSource("a", (_, _, _) =>
            {
                fetched = true;
                return Task.FromResult(MetadataGatheringResult.Skip("a"));
            }))
        ]);

        var run = await manager.FetchAsync(["missing"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, CancellationToken.None);

        Assert.Empty(run.Results);
        Assert.False(fetched);
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var manager = new MediaExtensionManager(
        [
            Provider("a", new StubSource("a", async (_, _, token) =>
            {
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);
                return MetadataGatheringResult.Skip("a");
            }))
        ]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.FetchAsync(["a"], Target(), "en", new Dictionary<string, string>(), LookupTimeout, cancellation.Token));
    }
}

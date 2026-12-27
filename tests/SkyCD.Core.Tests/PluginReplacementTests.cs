using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite.Models;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class PluginReplacementTests
{
    [Fact]
    public void KeepsTheReplacedPluginWhileASourceIsUncovered()
    {
        var old = Plugin("skycd.metadata-media-lookup", "music", "books");
        var music = Replaces(Plugin("skycd.metadata-musicbrainz", "music"), "skycd.metadata-media-lookup");
        var discovered = new DiscoveredPluginCollection { old, music };

        Assert.Empty(PluginReplacementPolicy.RemoveSuperseded(discovered));
        Assert.Contains(discovered, plugin => plugin.Id == "skycd.metadata-media-lookup");
        Assert.Empty(PluginReplacementPolicy.HiddenReplacedIds(discovered));
    }

    [Fact]
    public void SuppressesTheReplacedPluginWhenEverySourceIsCovered()
    {
        var old = Plugin("skycd.metadata-media-lookup", "music", "books");
        var music = Replaces(Plugin("skycd.metadata-musicbrainz", "music"), "skycd.metadata-media-lookup");
        var books = Replaces(Plugin("skycd.metadata-openlibrary", "books"), "skycd.metadata-media-lookup");
        var discovered = new DiscoveredPluginCollection { old, music, books };

        var superseded = PluginReplacementPolicy.RemoveSuperseded(discovered);

        Assert.Equal(["skycd.metadata-media-lookup"], superseded.Select(plugin => plugin.Id));
        Assert.Equal(2, discovered.Count);
        Assert.Equal(["skycd.metadata-media-lookup"], PluginReplacementPolicy.HiddenReplacedIds(discovered));
    }

    [Fact]
    public void HidesInstalledPlaceholdersOfReplacedPlugins()
    {
        var music = Replaces(Plugin("skycd.metadata-musicbrainz", "music"), "skycd.metadata-media-lookup");

        Assert.Equal(["skycd.metadata-media-lookup"],
            PluginReplacementPolicy.HiddenReplacedIds([music]));
    }

    [Fact]
    public void CopiesTheSavedEnabledStateToReplacements()
    {
        var repository = new MemoryPluginRepository();
        repository.Documents["skycd.metadata-media-lookup"] = Discovered("skycd.metadata-media-lookup", true);
        repository.Documents["skycd.metadata-musicbrainz"] = Discovered("skycd.metadata-musicbrainz", false);
        var music = Replaces(Plugin("skycd.metadata-musicbrainz", "music"), "skycd.metadata-media-lookup");

        PluginReplacementPreferences.Migrate([music], repository);

        Assert.True(repository.Documents["skycd.metadata-musicbrainz"].IsEnabled);
        Assert.False(repository.Documents["skycd.metadata-musicbrainz"].IsEnabledExplicitlySet);
    }

    [Fact]
    public void KeepsAnExplicitChoiceSavedForTheReplacement()
    {
        var repository = new MemoryPluginRepository();
        var old = Discovered("skycd.metadata-media-lookup", true);
        var replacement = Discovered("skycd.metadata-musicbrainz", false);
        replacement.IsEnabledExplicitlySet = true;
        repository.Documents[old.Id] = old;
        repository.Documents[replacement.Id] = replacement;
        var music = Replaces(Plugin("skycd.metadata-musicbrainz", "music"), "skycd.metadata-media-lookup");

        PluginReplacementPreferences.Migrate([music], repository);

        Assert.False(repository.Documents["skycd.metadata-musicbrainz"].IsEnabled);
    }

    [Fact]
    public void ActivatesEachSplitPluginOnlyWithItsOwnDependencies()
    {
        var audio = Plugin("audio.scanner");
        var ebook = Plugin("ebook.scanner");
        var comic = Plugin("comic.scanner");
        var music = Requires(Plugin("skycd.metadata-musicbrainz", "music"), "audio.scanner");
        var books = Requires(Plugin("skycd.metadata-openlibrary", "books"), "ebook.scanner", "comic.scanner");
        var active = new DiscoveredPluginCollection();

        active.Import([audio, ebook, comic, music, books],
        [
            Descriptor(audio, enabled: true),
            Descriptor(ebook, enabled: true),
            Descriptor(comic, enabled: true),
            Descriptor(music, enabled: true),
            Descriptor(books, enabled: false)
        ]);

        Assert.Contains(active, plugin => plugin.Id == "skycd.metadata-musicbrainz");
        Assert.DoesNotContain(active, plugin => plugin.Id == "skycd.metadata-openlibrary");
    }

    [Fact]
    public void KeepsASplitPluginOffWhileADependencyIsDisabled()
    {
        var audio = Plugin("audio.scanner");
        var music = Requires(Plugin("skycd.metadata-musicbrainz", "music"), "audio.scanner");
        var active = new DiscoveredPluginCollection();

        active.Import([audio, music],
        [
            Descriptor(audio, enabled: false),
            Descriptor(music, enabled: true)
        ]);

        Assert.Empty(active);
    }

    private static DiscoveredPlugin Requires(DiscoveredPlugin plugin, params string[] requiredIds) => new()
    {
        Id = plugin.Id,
        Name = plugin.Name,
        Version = plugin.Version,
        MinHostVersion = plugin.MinHostVersion,
        FileName = plugin.FileName,
        Capabilities = plugin.Capabilities,
        RequiredPluginIds = requiredIds
    };

    private static PluginDocument Descriptor(DiscoveredPlugin plugin, bool enabled) => new()
    {
        Id = plugin.Id,
        IsEnabled = enabled,
        IsAvailable = true,
        LastDiscoveredAt = DateTimeOffset.UtcNow
    };

    private static DiscoveredPlugin Plugin(string id, params string[] sources) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0, 0),
        MinHostVersion = new NuGetVersion(3, 0, 0),
        FileName = id + ".dll",
        Capabilities = sources.Select(source => (IPluginCapability)new SourceCapability(source)).ToArray()
    };

    private static DiscoveredPlugin Replaces(DiscoveredPlugin plugin, string replacedId) => new()
    {
        Id = plugin.Id,
        Name = plugin.Name,
        Version = plugin.Version,
        MinHostVersion = plugin.MinHostVersion,
        FileName = plugin.FileName,
        Capabilities = plugin.Capabilities,
        ReplacedPluginIds = [replacedId]
    };

    private static PluginDocument Discovered(string id, bool enabled) => new()
    {
        Id = id,
        IsEnabled = enabled,
        IsAvailable = true,
        LastDiscoveredAt = DateTimeOffset.UtcNow
    };

    private sealed class SourceCapability(string sourceId) : IMetadataGathererCapability
    {
        public string SourceId => sourceId;
        public string DisplayName => sourceId;
        public IReadOnlyList<string> KnownHosts => [];

        public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class MemoryPluginRepository : IRepository<PluginDocument>
    {
        public Dictionary<string, PluginDocument> Documents { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Type DocumentType => typeof(PluginDocument);
        public string CollectionName => "plugins";
        public DocumentPropertyBinding IdProperty => new("Id", null);
        public Collection Collection => throw new NotSupportedException();

        public void Initialize(Type documentType, string collectionName, Collection collection) =>
            throw new NotSupportedException();

        public PluginDocument? Get(string id) => Documents.GetValueOrDefault(id);

        public PluginDocument GetOrCreate(string id) => Documents.TryGetValue(id, out var document)
            ? document
            : Documents[id] = new PluginDocument { Id = id };

        public void Save(string id, PluginDocument value) => Documents[id] = value;

        public bool Delete(string id) => Documents.Remove(id);

        public IReadOnlyList<PluginDocument> GetAll() => Documents.Values.ToList();
    }
}

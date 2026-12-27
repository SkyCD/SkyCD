using PluginCompatibilityEvaluator = SkyCD.Runtime.PluginMarketplace.Discovery.PluginCompatibilityEvaluator;
using NuGet.Versioning;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using DryIoc;
using Avalonia.Platform.Storage;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;

using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Repositories;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Core.Tests;

public sealed class RuntimeCoverageTests
{
    [Fact]
    public void PluginCompatibilityEvaluator_RespectsMinAndMaxBounds()
    {
        var min = new NuGetVersion(3, 0, 0);
        var max = new NuGetVersion(4, 0, 0);

        Assert.True(PluginCompatibilityEvaluator.IsCompatible(min, max, new NuGetVersion(3, 5, 0)));
        Assert.False(PluginCompatibilityEvaluator.IsCompatible(min, max, new NuGetVersion(2, 9, 9)));
        Assert.False(PluginCompatibilityEvaluator.IsCompatible(min, max, new NuGetVersion(4, 0, 1)));
    }

    [Fact]
    public void FileFormatFilterCollection_CreatesPickerTypesWithAggregateEntries()
    {
        var collection = new FileFormatFilterCollection(
        [
            new FilePickerFileType("JSON") { Patterns = ["*.json"] },
            new FilePickerFileType("YAML") { Patterns = ["*.yaml", "*.yml"] }
        ]);

        var picker = collection.ToFilePickerTypes("All supported", "All files");

        Assert.Equal(4, picker.Count);
        Assert.Equal("All supported", picker[0].Name);
        Assert.Contains("*.json", picker[0].Patterns ?? []);
        Assert.Equal("All files", picker[^1].Name);
        Assert.Equal("*.*", (picker[^1].Patterns ?? []).Single());
    }

    [Fact]
    public async Task FileFormatManager_ResolvesFormatsAndExecutesReadWrite()
    {
        var readWriteCapability = new FakeFileFormatCapability(
            new("json", "JSON", [".json"], ["application/json"], true, true));
        var duplicateCapability = new FakeFileFormatCapability(
            new("json", "JSON Duplicate", [".json"], ["application/json"], true, true));
        var readOnlyCapability = new FakeFileReader(
            new("xml", "XML", [".xml"], ["application/xml"], true, false));

        var manager = new FileFormatManager([readWriteCapability, duplicateCapability, readOnlyCapability]);

        Assert.Equal(2, manager.GetOpenFormats().Count);
        Assert.Single(manager.GetSaveFormats());
        Assert.Equal("json", manager.GetPreferredSaveExtension());
        Assert.Same(readWriteCapability, manager.GetReaderFor("data.JSON"));

        using var catalog = await manager.ReadCatalog("data.json", "json");
        var items = await catalog.Items.GetAll().ToArrayAsync();
        Assert.Empty(items);

        using var workspace = new TestWorkspace();
        var output = workspace.GetPath("data.json");
        var length = await manager.WriteCatalogAsync("json", output, new CatalogItemCollection([]));
        Assert.Equal(0, length);
        Assert.True(File.Exists(output));
        Assert.Throws<FileFormatReadOnlyException>(() => manager.GetWriterForFormat("xml"));
    }

    [Fact]
    public void FileFormatManager_MatchesExtensions_WithOrWithoutDotOrWildcard()
    {
        var wildcardCapability = new FakeFileFormatCapability(
            new("legacy-scd", "SkyCD Text Format", ["*.scd"], ["application/vnd.skycd.scd"], true, true));
        var noDotCapability = new FakeFileFormatCapability(
            new("advanced-skycd", "SkyCD Advanced Format", ["ascd"], ["application/vnd.skycd.ascd"], true, true));

        var manager = new FileFormatManager([wildcardCapability, noDotCapability]);

        Assert.Same(wildcardCapability, manager.GetReaderFor("example.scd"));
        Assert.Same(noDotCapability, manager.GetReaderFor("example.ASCD"));
        Assert.Equal("legacy-scd", manager.ResolveFormatId(null, "example.scd", forWrite: false));
        Assert.Equal("advanced-skycd", manager.ResolveFormatId(null, "example.ascd", forWrite: false));
    }

    [Fact]
    public void DiscoveredPlugin_ToDocument_MapsPluginToDocument()
    {
        var discovered = new DiscoveredPlugin
        {
            Id = "plugin.id",
            Name = "Plugin",
            Author = new PluginAuthorDocument { Name = "Author", Url = "https://example.test" },
            ProjectUrl = "https://project.test",
            Version = new Version(1, 2, 3),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            MaxHostVersion = new NuGetVersion(3, 9, 0),
            Description = "description",
            FileName = "plugin.dll",
            Capabilities = []
        };

        var document = discovered.ToDocument();

        Assert.Equal("plugin.id", document.Id);
        Assert.Equal("Plugin", document.Name);
        Assert.Equal("1.2.3", document.Version);
        Assert.Equal("3.0.0", document.Constraints.MinHostVersion);
        Assert.Equal("3.9.0", document.Constraints.MaxHostVersion);
        Assert.True(document.IsEnabled);
        Assert.True(document.IsAvailable);
        Assert.NotEqual(default, document.LastDiscoveredAt);
    }

    [Fact]
    public void PluginRepository_SearchesStoredNamesBySubstring()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("plugin-search"));
        var repository = new RepositoryManager(database).For<PluginDocument>();
        repository.Save("one", new PluginDocument { Id = "one", Name = "Éditeur Audio" });
        repository.Save("audio-id", new PluginDocument { Id = "audio-id", Name = "Video Player", IsAvailable = false });

        Assert.Equal("one", Assert.Single(PluginRepository.SearchIdsByName(repository, "DITEUR AU")));
        Assert.Equal("audio-id", Assert.Single(PluginRepository.SearchIdsByName(repository, "eo PLAY")));
        Assert.Empty(PluginRepository.SearchIdsByName(repository, "audio-id"));
        Assert.Empty(PluginRepository.SearchIdsByName(repository, "%"));
    }

    [Fact]
    public void PluginRepository_UpsertPreservesEnabledAndMarksMissingUnavailable()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateDirectory(Path.Combine("skycd-plugin-runtime-tests", Guid.NewGuid().ToString("N")));

        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", path);
        var repositoryManager = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<PluginRepository>(repositoryManager.For<PluginDocument>());

        repository.Save("a", new PluginDocument { Id = "a", Name = "A", IsEnabled = false, Constraints = null! });
        repository.Save("b", new PluginDocument { Id = "b", Name = "B" });
        repository.Save("c",
            new PluginDocument { Id = "c", Name = "C", IsEnabled = false, IsAvailable = false, Constraints = null! });

        repository.Save("d", new PluginDocument
        {
            Id = "d",
            Name = "D",
            IsEnabled = false,
            IsAvailable = false,
            LastDiscoveredAt = DateTimeOffset.UtcNow
        });

        repository.UpsertPluginDocuments(
        [
            new PluginDocument { Id = "a", Name = "A updated" },
            new PluginDocument { Id = "c", Name = "C updated" },
            new PluginDocument { Id = "d", Name = "D updated" }
        ]);

        var all = repository.GetAll().OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();

        Assert.Equal(4, all.Length);
        Assert.False(all.Single(x => x.Id == "a").IsEnabled);
        Assert.True(all.Single(x => x.Id == "c").IsEnabled);
        Assert.False(all.Single(x => x.Id == "d").IsEnabled);
        Assert.True(all.Single(x => x.Id == "d").IsAvailable);
        Assert.True(all.Single(x => x.Id == "b").IsAvailable == false);
        Assert.NotNull(all.Single(x => x.Id == "a").Constraints);
    }

    [Fact]
    public void PluginServiceRegistrator_RegistersCapabilityTypesForPlugin()
    {
        using var services = new DryIoc.Container();
        var instance = new FakePluginCapability();
        var plugin = new DiscoveredPlugin
        {
            Id = "test.plugin",
            Name = "Test Plugin",
            Version = new Version(1, 0, 0),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "test.plugin.dll",
            Capabilities = [instance]
        };
        PluginServiceRegistrator.RegisterCapabilities(services, plugin);

        Assert.NotNull(services.Resolve<IFakePluginCapability>(ifUnresolved: IfUnresolved.ReturnDefault));
        Assert.NotNull(services.Resolve<IFakePluginCapability>(serviceKey: typeof(IFakePluginCapability),
            ifUnresolved: IfUnresolved.ReturnDefault));
    }

    [Fact]
    public void FileFormatManager_PrefersLongestMatchingExtension()
    {
        var gzip = new FakeFileFormatCapability(new("gzip", "GZip", [".gz"], [], true, true));
        var tar = new FakeFileFormatCapability(new("tar", "Tar", ["*.tar.gz", ".tgz"], [], true, true));
        var manager = new FileFormatManager([gzip, tar]);
        Assert.Same(tar, manager.GetReaderFor("catalog.TAR.GZ"));
        Assert.Equal("tar", manager.ResolveFormatId(null, "catalog.TAR.GZ", forWrite: false));
        Assert.Equal("tar", manager.ResolveFormatId(null, "catalog.TAR.GZ", forWrite: true));
        Assert.Same(gzip, manager.GetReaderFor("catalog.gz"));
        Assert.Throws<UnsupportedFileFormatException>(() => manager.GetReaderFor("catalog.tar.gz.bak"));
    }

    private interface IFakePluginCapability : IPluginCapability
    {
    }

    private sealed class FakePluginCapability : IFakePluginCapability
    {
    }

    private class FakeFileReader(FileFormatDescriptor descriptor) : IFileReaderCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } = descriptor;

        public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FakeFileFormatCapability(FileFormatDescriptor descriptor)
        : FakeFileReader(descriptor), IFileWriterCapability
    {
        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }
}

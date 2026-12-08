using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Couchbase;
using SkyCD.Core.Storage;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AppPluginStorageApiTests
{
    [Fact]
    public void AppStorageIsAvailableWithoutAnOpenCatalog()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);

        var hosts = new AppPluginStorageApiFactory(databaseManager)
            .ForPlugin("skycd.sftp")
            .OpenCollection("trusted-hosts");
        hosts.Upsert("example.com:22", new Dictionary<string, object?> { ["fingerprint"] = "SHA256:abc" });

        var record = hosts.Get("example.com:22");

        Assert.NotNull(record);
        Assert.Equal("SHA256:abc", record!.Fields["fingerprint"]);
        Assert.Single(hosts.GetAll());
    }

    [Fact]
    public void TemporaryCollectionsAreIndependentAndRemovedWhenDisposed()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(databaseManager).ForPlugin("skycd.test");
        var persistent = storage.OpenCollection("scratch");
        using var first = storage.CreateTemporaryCollection("scratch");
        using var second = storage.CreateTemporaryCollection("scratch");
        first.Upsert("record", new Dictionary<string, object?> { ["value"] = "temporary" });

        Assert.Single(first.GetAll());
        Assert.Empty(second.GetAll());
        Assert.Empty(persistent.GetAll());

        first.Dispose();
        first.Dispose();
        second.Dispose();

        Assert.Empty(database.GetCollections("plugin-temporary"));
    }

    [Fact]
    public void AppStorageSurvivesRestartAndStaysIsolatedPerPlugin()
    {
        using var workspace = new TestWorkspace();
        using (var databaseManager = new DatabaseManager())
        {
            databaseManager.Connect("default", workspace.Root);
            var factory = new AppPluginStorageApiFactory(databaseManager);
            factory.ForPlugin("skycd.sftp").OpenCollection("trusted-hosts")
                .Upsert("example.com:22", new Dictionary<string, object?> { ["fingerprint"] = "SHA256:abc", ["port"] = 22L });
            factory.ForPlugin("skycd.other").OpenCollection("trusted-hosts")
                .Upsert("marker", new Dictionary<string, object?> { ["note"] = "mine" });
        }

        using (var reopened = new DatabaseManager())
        {
            reopened.Connect("default", workspace.Root);
            var factory = new AppPluginStorageApiFactory(reopened);

            var sftp = factory.ForPlugin("skycd.sftp").OpenCollection("trusted-hosts");
            var record = Assert.IsType<PluginDocumentRecord>(sftp.Get("example.com:22"));
            Assert.Equal("SHA256:abc", record.Fields["fingerprint"]);
            Assert.Equal(22L, Convert.ToInt64(record.Fields["port"]));

            var other = factory.ForPlugin("skycd.other").OpenCollection("trusted-hosts");
            Assert.Null(other.Get("example.com:22"));
            var marker = Assert.Single(other.GetAll());
            Assert.Equal("mine", marker.Fields["note"]);
        }
    }

    [Fact]
    public void DiscoveredCapabilityOpensExistingSettingsForItsPluginId()
    {
        using var workspace = new TestWorkspace();
        var assembly = typeof(SettingsCapability).Assembly;
        var pluginId = assembly.GetName().Name!;

        using (var original = new DatabaseManager())
        {
            original.Connect("default", workspace.Root);
            var database = original.GetDatabase();
            var legacyName = $"plugin-{pluginId.ToLowerInvariant().Replace('.', '-')}-trusted-hosts";
            var legacy = database.CreateCollection(legacyName);
            using var record = new global::Couchbase.Lite.MutableDocument("example.com:22");
            record.SetString("Id", record.Id);
            record.SetString("fingerprint", "SHA256:abc");
            legacy.Save(record);
        }

        using var reopened = new DatabaseManager();
        reopened.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(reopened);
        storage.ForPlugin("another-plugin").OpenCollection("trusted-hosts")
            .Upsert("example.com:22", new Dictionary<string, object?> { ["fingerprint"] = "SHA256:other" });

        var factory = new DiscoveredPluginFactory(resolveDataStorage: storage.ForPlugin);
        var plugin = factory.BuildFromAssembly(assembly);
        var capability = Assert.Single(plugin.Capabilities.OfType<SettingsCapability>());

        Assert.Equal(pluginId, plugin.Id);
        Assert.Equal("SHA256:abc", capability.Hosts.Get("example.com:22")?.Fields["fingerprint"]);
    }

    private sealed class SettingsCapability(IPluginDataStorage storage) : IPluginCapability
    {
        public IPluginCollection Hosts { get; } = storage.OpenCollection("trusted-hosts");
    }

    [Fact]
    public void AppStorageDoesNotRequireCatalogWhileCatalogStorageDoes()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);

        var app = new AppPluginStorageApiFactory(databaseManager)
            .ForPlugin("skycd.sftp")
            .OpenCollection("trusted-hosts");
        app.Upsert("host", new Dictionary<string, object?> { ["ok"] = "1" });
        Assert.NotNull(app.Get("host"));

        var catalogState = new OpenCatalogState();
        Assert.Throws<PluginStorageUnavailableException>(() =>
            new PluginStorageApiFactory(catalogState).ForPlugin("skycd.sftp").OpenCollection("trusted-hosts"));
    }
}

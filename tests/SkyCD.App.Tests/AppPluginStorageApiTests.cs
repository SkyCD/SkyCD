using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Storage;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed class TrustedHostRecord : IPluginRecord
{
    public string Id { get; set; } = string.Empty;
    public string? Fingerprint { get; set; }
    public long? Port { get; set; }
    public string? Note { get; set; }
    public string? Owner { get; set; }
}

public sealed class PluginStorageSettings : IModel
{
    public string? Endpoint { get; set; }
    public int Retries { get; set; }
}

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
            .OpenTable<TrustedHostRecord>("trusted-hosts");
        hosts.Upsert(new TrustedHostRecord
        {
            Id = "example.com:22",
            Fingerprint = "SHA256:abc",
            Port = 22,
            Note = "prod"
        });

        var record = hosts.Get("example.com:22");

        Assert.NotNull(record);
        Assert.Equal("SHA256:abc", record!.Fingerprint);
        Assert.Equal(22, record.Port);
        Assert.Single(hosts.GetAll());
        Assert.True(hosts.Delete("example.com:22"));
        Assert.False(hosts.Delete("example.com:22"));
        Assert.Null(hosts.Get("example.com:22"));
    }

    [Fact]
    public void TemporaryTablesAreIndependentAndRemovedWhenDisposed()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(databaseManager).ForPlugin("skycd.test");
        var persistent = storage.OpenTable<TrustedHostRecord>("scratch");
        using var first = storage.CreateTemporaryTable<TrustedHostRecord>("scratch");
        using var second = storage.CreateTemporaryTable<TrustedHostRecord>("scratch");
        first.Upsert(new TrustedHostRecord { Id = "record", Note = "temporary" });

        Assert.Single(first.GetAll());
        Assert.Empty(second.GetAll());
        Assert.Empty(persistent.GetAll());

        first.Dispose();
        first.Dispose();
        second.Dispose();

        Assert.Throws<ObjectDisposedException>(() => first.GetAll());
        Assert.Empty(database.GetCollections("plugin-temporary"));
    }

    [Fact]
    public void PluginTablesSurviveRestartAndStayIsolatedPerPlugin()
    {
        using var workspace = new TestWorkspace();
        using (var databaseManager = new DatabaseManager())
        {
            databaseManager.Connect("default", workspace.Root);
            var factory = new AppPluginStorageApiFactory(databaseManager);
            factory.ForPlugin("skycd.sftp").OpenTable<TrustedHostRecord>("trusted-hosts")
                .Upsert(new TrustedHostRecord
                {
                    Id = "example.com:22",
                    Fingerprint = "SHA256:abc",
                    Port = 22
                });
            factory.ForPlugin("skycd.other").OpenTable<TrustedHostRecord>("trusted-hosts")
                .Upsert(new TrustedHostRecord { Id = "marker", Note = "mine" });
        }

        using (var reopened = new DatabaseManager())
        {
            reopened.Connect("default", workspace.Root);
            var factory = new AppPluginStorageApiFactory(reopened);

            var sftp = factory.ForPlugin("skycd.sftp").OpenTable<TrustedHostRecord>("trusted-hosts");
            var record = Assert.IsType<TrustedHostRecord>(sftp.Get("example.com:22"));
            Assert.Equal("SHA256:abc", record.Fingerprint);
            Assert.Equal(22, record.Port);

            var other = factory.ForPlugin("skycd.other").OpenTable<TrustedHostRecord>("trusted-hosts");
            Assert.Null(other.Get("example.com:22"));
            var marker = Assert.Single(other.GetAll());
            Assert.Equal("mine", marker.Note);
        }
    }

    [Fact]
    public void PluginTableNamesCannotCollideAcrossPluginIdentities()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(databaseManager);

        var first = factory.ForPlugin("skycd.alpha-beta").OpenTable<TrustedHostRecord>("notes");
        first.Upsert(new TrustedHostRecord { Id = "marker", Note = "private" });

        Assert.Null(factory.ForPlugin("skycd.alpha").OpenTable<TrustedHostRecord>("beta-notes").Get("marker"));
        Assert.Null(factory.ForPlugin("skycd-alpha-beta").OpenTable<TrustedHostRecord>("notes").Get("marker"));
        Assert.NotNull(factory.ForPlugin("SKYCD.ALPHA-BETA").OpenTable<TrustedHostRecord>("NOTES").Get("marker"));
    }

    [Fact]
    public void MainTableStoresOneTypedSettingsRecordPerPluginInSharedTable()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(databaseManager);
        var sftp = factory.ForPlugin("skycd.sftp").OpenMainTable<PluginStorageSettings>();
        var other = factory.ForPlugin("skycd.other").OpenMainTable<PluginStorageSettings>();

        Assert.Null(sftp.Get().Endpoint);
        Assert.Equal(0, sftp.Get().Retries);

        sftp.Save(new PluginStorageSettings { Endpoint = "sftp.example.com", Retries = 2 });
        other.Save(new PluginStorageSettings { Endpoint = "other.example.com", Retries = 5 });

        Assert.Equal("sftp.example.com", factory.ForPlugin("skycd.sftp").OpenMainTable<PluginStorageSettings>().Get().Endpoint);
        Assert.Equal(2, factory.ForPlugin("skycd.sftp").OpenMainTable<PluginStorageSettings>().Get().Retries);
        Assert.Equal("other.example.com", factory.ForPlugin("skycd.other").OpenMainTable<PluginStorageSettings>().Get().Endpoint);
        Assert.Equal(5, factory.ForPlugin("skycd.other").OpenMainTable<PluginStorageSettings>().Get().Retries);
        Assert.Equal(2UL, database.GetCollection("plugin-configurations")!.Count);
    }

    [Fact]
    public async Task TableQueriesFilterOrderPageProjectAndAggregateInStore()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var hosts = new AppPluginStorageApiFactory(databaseManager)
            .ForPlugin("skycd.sftp").OpenTable<TrustedHostRecord>("trusted-hosts");
        hosts.Upsert(new TrustedHostRecord { Id = "a", Fingerprint = "fp-a", Port = 22, Note = "alpha", Owner = "me" });
        hosts.Upsert(new TrustedHostRecord { Id = "b", Fingerprint = "fp-b", Port = 2200, Note = "beta", Owner = "me" });
        hosts.Upsert(new TrustedHostRecord { Id = "c", Fingerprint = "fp-c", Port = 443, Note = "gamma", Owner = "other" });

        var filtered = hosts.Query().Where(record => record.Port >= 22 && record.Owner == "me")
            .OrderByDescending(record => record.Port).ToList();
        Assert.Equal(["b", "a"], filtered.Select(record => record.Id));

        var paged = hosts.Query().OrderBy(record => record.Id).Skip(1).Take(1).ToList();
        Assert.Equal("b", Assert.Single(paged).Id);

        var projection = hosts.Query().Where(record => record.Note != null)
            .OrderBy(record => record.Note).Select(record => record.Fingerprint).ToList();
        Assert.Equal(["fp-a", "fp-b", "fp-c"], projection);

        var owners = hosts.Query().Where(record => record.Port > 100)
            .LongCount(record => record.Owner == "me");
        Assert.Equal(1L, owners);
        Assert.Equal(2, hosts.Query().Count(record => record.Owner == "me"));
        Assert.True(hosts.Query().Any(record => record.Port == 443));
        Assert.False(hosts.Query().Any(record => record.Port == 8080));

        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await Task.Run(() => hosts.Query().Where(record => record.Id.Contains("a")).ToList()));
    }

    [Fact]
    public async Task DiscoveredCapabilityOpensExistingSettingsForItsPluginId()
    {
        using var workspace = new TestWorkspace();
        var assembly = typeof(SettingsCapability).Assembly;
        var pluginId = assembly.GetName().Name!;

        using (var original = new DatabaseManager())
        {
            original.Connect("default", workspace.Root);
            new AppPluginStorageApiFactory(original).ForPlugin(pluginId).OpenTable<TrustedHostRecord>("trusted-hosts")
                .Upsert(new TrustedHostRecord { Id = "example.com:22", Fingerprint = "SHA256:abc" });
        }

        using var reopened = new DatabaseManager();
        reopened.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(reopened);
        storage.ForPlugin("another-plugin").OpenTable<TrustedHostRecord>("trusted-hosts")
            .Upsert(new TrustedHostRecord { Id = "example.com:22", Fingerprint = "SHA256:other" });

        var factory = new DiscoveredPluginFactory(resolveDataStorage: storage.ForPlugin);
        var plugin = factory.BuildFromAssembly(assembly);
        var capability = Assert.Single(plugin.Capabilities.OfType<SettingsCapability>());

        Assert.Equal(pluginId, plugin.Id);
        Assert.Equal("SHA256:abc", capability.Hosts.Get("example.com:22")?.Fingerprint);
    }

    public sealed class SettingsCapability(IPluginDatabaseService storage) : IPluginCapability
    {
        public IPluginTableRepository<TrustedHostRecord> Hosts { get; } = storage.OpenTable<TrustedHostRecord>("trusted-hosts");
    }
}

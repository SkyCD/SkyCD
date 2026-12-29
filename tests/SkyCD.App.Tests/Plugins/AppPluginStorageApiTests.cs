using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Storage;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.App.Tests;

public sealed class TrustedHostRecord : IModel<string>
{
    public string Id { get; set; } = string.Empty;
    public string? Fingerprint { get; set; }
    public long? Port { get; set; }
    public string? Note { get; set; }
    public string? Owner { get; set; }
}

public sealed class PluginStorageSettings : IModel<string>
{
    public string Id => "settings";
    public string? Endpoint { get; set; }
    public int Retries { get; set; }
}

public sealed class AppPluginStorageApiTests
{
    private sealed class NumericRecord : IModel<int>
    {
        public int Id { get; init; }
        public string? Value { get; init; }
    }

    [Fact]
    public async Task TypedCollectionPublishesCommittedChangesAcrossHandles()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(database);
        var first = factory.ForPlugin("test").GetCollection<NumericRecord, int>("records");
        var second = factory.ForPlugin("test").GetCollection<NumericRecord, int>("records");
        var other = factory.ForPlugin("other").GetCollection<NumericRecord, int>("records");
        var events = new List<string?>();
        var otherEvents = new List<int>();
        first.Changed += (_, model) => events.Add(model.Value);
        other.Changed += (_, model) => otherEvents.Add(model.Id);
        second[42] = new NumericRecord { Id = 42, Value = "first" };
        Assert.Equal("first", (await first.FindByIdAsync(42))?.Value);
        second[42] = new NumericRecord { Id = 42, Value = "second" };
        second[42] = new NumericRecord { Id = 42, Value = "second" };
        Assert.Throws<ArgumentException>(() => second[43] = new NumericRecord { Id = 42 });
        second.Clear();
        Assert.Equal(["first", "second", "second"], events);
        Assert.Null(first.FindById(42));
        Assert.Empty(otherEvents);
        Assert.Throws<InvalidOperationException>(() => factory.ForPlugin("test").GetCollection<TrustedHostRecord, string>("records"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransactionSharesReadsAndWritesAcrossTablesAndSettings(bool commit)
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(database);
        var storage = factory.ForPlugin("test");
        var first = storage.GetCollection<NumericRecord, int>("first");
        var second = storage.GetCollection<NumericRecord, int>("second");
        var settings = storage.GetSettingsCollection<PluginStorageSettings, string>();
        var other = factory.ForPlugin("other").GetCollection<NumericRecord, int>("first");
        var observer = factory.ForPlugin("test").GetCollection<NumericRecord, int>("first");
        var changes = new List<string?>();
        observer.Changed += (_, model) => changes.Add(model.Value);
        second.Changed += (_, model) => changes.Add(model.Value);
        settings.Changed += (_, model) => changes.Add(model.Endpoint);
        var query = second.Where(record => record.Id == 2);
        var settingsQuery = settings.Select(record => record.Endpoint);
        var cleanedUp = false;

        Task<int> RunTransaction() => first.InTransactionAsync(async token =>
        {
            first.Add(new NumericRecord { Id = 1, Value = "first" });
            await Task.Run(() =>
            {
                second.Add(new NumericRecord { Id = 2, Value = "second" });
                settings.Save(new PluginStorageSettings { Endpoint = "settings" });
                Assert.Equal("first", first.FindById(1)?.Value);
                Assert.Equal("second", Assert.Single(query.ToList()).Value);
                Assert.Equal("settings", settings.Get().Endpoint);
                Assert.Equal("settings", settingsQuery.Single());
                Assert.Empty(changes);
                Assert.Throws<InvalidOperationException>(() => other.FindById(1));
            }, token).ConfigureAwait(false);

            if (!commit)
                throw new InvalidOperationException("Roll back the update.");
            return query.Count();
        }, onRollback: () =>
        {
            Assert.Null(first.FindById(1));
            Assert.Empty(query);
            Assert.Null(settings.Get().Endpoint);
            cleanedUp = true;
            return Task.CompletedTask;
        });

        if (commit)
        {
            Assert.Equal(1, await RunTransaction().WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(["first", "second", "settings"], changes);
            Assert.Equal("first", observer.FindById(1)?.Value);
            Assert.False(cleanedUp);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RunTransaction().WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("Roll back the update.", failure.Message);
            Assert.Empty(changes);
            Assert.Null(observer.FindById(1));
            Assert.True(cleanedUp);
        }

        Assert.Null(other.FindById(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransactionCancellationRunsCleanupAfterRollback(bool cleanupFails)
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(database).ForPlugin("test");
        var table = storage.GetCollection<NumericRecord, int>("records");
        using var cancellation = new CancellationTokenSource();
        var cleanupRan = false;

        Task<int> CancelTransaction() => table.InTransactionAsync(token =>
        {
            table.Add(new NumericRecord { Id = 1, Value = "uncommitted" });
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(1);
        }, onRollback: () =>
        {
            Assert.Null(table.FindById(1));
            cleanupRan = true;
            return cleanupFails
                ? Task.FromException(new InvalidOperationException("Cleanup failed."))
                : Task.CompletedTask;
        }, cancellationToken: cancellation.Token);

        if (cleanupFails)
        {
            var failure = await Assert.ThrowsAsync<AggregateException>(CancelTransaction);
            Assert.IsAssignableFrom<OperationCanceledException>(failure.InnerExceptions[0]);
            Assert.Equal("Cleanup failed.", failure.InnerExceptions[1].Message);
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(CancelTransaction);
        }

        Assert.True(cleanupRan);
        Assert.Empty(table);
    }

    [Fact]
    public void SettingsNotifyAfterSaveAndResetAcrossHandles()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(database);
        var subscriber = factory.ForPlugin("test").GetSettingsCollection<PluginStorageSettings, string>();
        var writer = factory.ForPlugin("test").GetSettingsCollection<PluginStorageSettings, string>();
        var events = new List<string?>();
        subscriber.Changed += (_, model) =>
        {
            Assert.Equal(model.Endpoint, subscriber.Get().Endpoint);
            events.Add(model.Endpoint);
        };
        var draft = writer.Get();
        draft.Endpoint = "example.test";
        Assert.Empty(events);
        writer.Save(draft);
        writer.Save(draft);
        writer.Clear();
        Assert.Equal(["example.test", null], events);
        Assert.Equal("settings", subscriber.FindById("settings")?.Id);
    }

    [Fact]
    public void SettingsNotificationIsDeferredUntilBatchSucceeds()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var store = new SkyCD.Plugin.Runtime.Configuration.PluginConfigurationStore(
            new RepositoryManager(database).For<SkyCD.Plugin.Runtime.Documents.PluginConfigurationDocument>());
        var collection = new AppPluginStorageApiFactory(database).ForPlugin("test").GetSettingsCollection<PluginStorageSettings, string>();
        var changes = new List<string?>();
        collection.Changed += (_, model) => changes.Add(model.Endpoint);
        var batch = new Dictionary<string, IReadOnlyDictionary<string, string?>>
        {
            ["test"] = new Dictionary<string, string?> { ["endpoint"] = "saved" }
        };
        Assert.Throws<InvalidOperationException>(() => store.SaveBatch(batch,
            () => throw new InvalidOperationException("reject batch")));
        Assert.Empty(changes);
        Assert.Null(collection.Get().Endpoint);
        store.SaveBatch(batch, () => Assert.Empty(changes));
        Assert.Equal(["saved"], changes);
    }

    [Fact]
    public void AppStorageIsAvailableWithoutAnOpenCatalog()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);

        var hosts = new AppPluginStorageApiFactory(databaseManager)
            .ForPlugin("skycd.sftp")
            .GetCollection<TrustedHostRecord, string>("trusted-hosts");
        hosts.Add(new TrustedHostRecord
        {
            Id = "example.com:22",
            Fingerprint = "SHA256:abc",
            Port = 22,
            Note = "prod"
        });

        var record = hosts.FindById("example.com:22");

        Assert.NotNull(record);
        Assert.Equal("SHA256:abc", record!.Fingerprint);
        Assert.Equal(22, record.Port);
        Assert.Single(hosts.ToList());
        Assert.True(hosts.Remove(new TrustedHostRecord { Id = "example.com:22" }));
        Assert.False(hosts.Remove(new TrustedHostRecord { Id = "example.com:22" }));
        Assert.Null(hosts.FindById("example.com:22"));
    }

    [Fact]
    public void TemporaryTablesAreIndependentAndRemovedWhenDisposed()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(databaseManager).ForPlugin("skycd.test");
        var persistent = storage.GetCollection<TrustedHostRecord, string>("scratch");
        using var first = storage.CreateTemporaryCollection<TrustedHostRecord, string>("scratch");
        using var second = storage.CreateTemporaryCollection<TrustedHostRecord, string>("scratch");
        first.Add(new TrustedHostRecord { Id = "record", Note = "temporary" });

        Assert.Single(first.ToList());
        Assert.Empty(second.ToList());
        Assert.Empty(persistent.ToList());

        first.Dispose();
        first.Dispose();
        second.Dispose();

        Assert.Throws<ObjectDisposedException>(() => first.ToList());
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
            factory.ForPlugin("skycd.sftp").GetCollection<TrustedHostRecord, string>("trusted-hosts")
                .Add(new TrustedHostRecord
                {
                    Id = "example.com:22",
                    Fingerprint = "SHA256:abc",
                    Port = 22
                });
            factory.ForPlugin("skycd.other").GetCollection<TrustedHostRecord, string>("trusted-hosts")
                .Add(new TrustedHostRecord { Id = "marker", Note = "mine" });
        }

        using (var reopened = new DatabaseManager())
        {
            reopened.Connect("default", workspace.Root);
            var factory = new AppPluginStorageApiFactory(reopened);

            var sftp = factory.ForPlugin("skycd.sftp").GetCollection<TrustedHostRecord, string>("trusted-hosts");
            var record = Assert.IsType<TrustedHostRecord>(sftp.FindById("example.com:22"));
            Assert.Equal("SHA256:abc", record.Fingerprint);
            Assert.Equal(22, record.Port);

            var other = factory.ForPlugin("skycd.other").GetCollection<TrustedHostRecord, string>("trusted-hosts");
            Assert.Null(other.FindById("example.com:22"));
            var marker = Assert.Single(other.ToList());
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

        var first = factory.ForPlugin("skycd.alpha-beta").GetCollection<TrustedHostRecord, string>("notes");
        first.Add(new TrustedHostRecord { Id = "marker", Note = "private" });

        Assert.Null(factory.ForPlugin("skycd.alpha").GetCollection<TrustedHostRecord, string>("beta-notes").FindById("marker"));
        Assert.Null(factory.ForPlugin("skycd-alpha-beta").GetCollection<TrustedHostRecord, string>("notes").FindById("marker"));
        Assert.NotNull(factory.ForPlugin("SKYCD.ALPHA-BETA").GetCollection<TrustedHostRecord, string>("NOTES").FindById("marker"));
    }

    [Fact]
    public void MainTableStoresOneTypedSettingsRecordPerPluginInSharedTable()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(databaseManager);
        var sftp = factory.ForPlugin("skycd.sftp").GetSettingsCollection<PluginStorageSettings, string>();
        var other = factory.ForPlugin("skycd.other").GetSettingsCollection<PluginStorageSettings, string>();

        Assert.Null(sftp.Get().Endpoint);
        Assert.Equal(0, sftp.Get().Retries);

        sftp.Save(new PluginStorageSettings { Endpoint = "sftp.example.com", Retries = 2 });
        other.Save(new PluginStorageSettings { Endpoint = "other.example.com", Retries = 5 });

        Assert.Equal("sftp.example.com", factory.ForPlugin("skycd.sftp").GetSettingsCollection<PluginStorageSettings, string>().Get().Endpoint);
        Assert.Equal(2, factory.ForPlugin("skycd.sftp").GetSettingsCollection<PluginStorageSettings, string>().Get().Retries);
        Assert.Equal("other.example.com", factory.ForPlugin("skycd.other").GetSettingsCollection<PluginStorageSettings, string>().Get().Endpoint);
        Assert.Equal(5, factory.ForPlugin("skycd.other").GetSettingsCollection<PluginStorageSettings, string>().Get().Retries);
        Assert.Equal(2UL, database.GetCollection("plugin-configurations")!.Count);
    }

    [Fact]
    public async Task TableQueriesFilterOrderPageProjectAndAggregateInStore()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var hosts = new AppPluginStorageApiFactory(databaseManager)
            .ForPlugin("skycd.sftp").GetCollection<TrustedHostRecord, string>("trusted-hosts");
        hosts.Add(new TrustedHostRecord { Id = "a", Fingerprint = "fp-a", Port = 22, Note = "alpha", Owner = "me" });
        hosts.Add(new TrustedHostRecord { Id = "b", Fingerprint = "fp-b", Port = 2200, Note = "beta", Owner = "me" });
        hosts.Add(new TrustedHostRecord { Id = "c", Fingerprint = "fp-c", Port = 443, Note = "gamma", Owner = "other" });

        var filtered = hosts.Where(record => record.Port >= 22 && record.Owner == "me")
            .OrderByDescending(record => record.Port).ToList();
        Assert.Equal(["b", "a"], filtered.Select(record => record.Id));

        var paged = hosts.OrderBy(record => record.Id).Skip(1).Take(1).ToList();
        Assert.Equal("b", Assert.Single(paged).Id);

        var projection = hosts.Where(record => record.Note != null)
            .OrderBy(record => record.Note).Select(record => record.Fingerprint).ToList();
        Assert.Equal(["fp-a", "fp-b", "fp-c"], projection);

        var owners = hosts.Where(record => record.Port > 100)
            .LongCount(record => record.Owner == "me");
        Assert.Equal(1L, owners);
        Assert.Equal(2, hosts.Count(record => record.Owner == "me"));
        Assert.True(hosts.Any(record => record.Port == 443));
        Assert.False(hosts.Any(record => record.Port == 8080));

        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await Task.Run(() => hosts.Where(record => record.Id.Contains("a")).ToList()));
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
            new AppPluginStorageApiFactory(original).ForPlugin(pluginId).GetCollection<TrustedHostRecord, string>("trusted-hosts")
                .Add(new TrustedHostRecord { Id = "example.com:22", Fingerprint = "SHA256:abc" });
        }

        using var reopened = new DatabaseManager();
        reopened.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(reopened);
        storage.ForPlugin("another-plugin").GetCollection<TrustedHostRecord, string>("trusted-hosts")
            .Add(new TrustedHostRecord { Id = "example.com:22", Fingerprint = "SHA256:other" });

        var factory = new DiscoveredPluginFactory(resolveDataStorage: storage.ForPlugin);
        var plugin = factory.BuildFromAssembly(assembly);
        var capability = Assert.Single(plugin.Capabilities.OfType<SettingsCapability>());

        Assert.Equal(pluginId, plugin.Id);
        Assert.Equal("SHA256:abc", capability.Hosts.FindById("example.com:22")?.Fingerprint);
    }

    public sealed class SettingsCapability(IPluginDatabaseService storage) : IPluginCapability
    {
        public IPluginCollection<TrustedHostRecord, string> Hosts { get; } = storage.GetCollection<TrustedHostRecord, string>("trusted-hosts");
    }
}

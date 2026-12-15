using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Storage;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Services;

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
    public void LegacyLoansStorageIsCopiedOnceAndRemainsPluginScoped()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        var database = databaseManager.Connect("default", workspace.Root);
        var borrowers = database.CreateCollection("borrowers");
        var loans = database.CreateCollection("loans");
        using var borrower = new Couchbase.Lite.MutableDocument("borrower");
        borrower.SetString("Name", "Sam");
        borrowers.Save(borrower);
        using var loan = new Couchbase.Lite.MutableDocument("loan");
        loan.SetString("BorrowerId", borrower.Id);
        loans.Save(loan);

        var factory = new AppPluginStorageApiFactory(databaseManager);
        Assert.Empty(factory.ForPlugin("skycd.other").OpenCollection("borrowers").GetAll());

        var storage = factory.ForPlugin("skycd.loans");
        var migratedBorrower = Assert.Single(storage.OpenCollection("borrowers").GetAll());
        Assert.Equal("Sam", migratedBorrower.Fields["Name"]);
        Assert.Equal(borrower.Id, storage.OpenCollection("loans").Get("loan")?.Fields["BorrowerId"]);

        storage.OpenCollection("loans").Delete("loan");
        Assert.Empty(factory.ForPlugin("skycd.loans").OpenCollection("loans").GetAll());
        using var original = loans.GetDocument("loan");
        Assert.NotNull(original);
    }

    [Fact]
    public void PluginBatchRollsBackWritesAcrossCollections()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var storage = new AppPluginStorageApiFactory(databaseManager).ForPlugin("skycd.test");
        var first = storage.OpenCollection("first");
        var second = storage.OpenCollection("second");

        Assert.Throws<InvalidOperationException>(() => storage.RunInBatch(() =>
        {
            first.Upsert("one", new Dictionary<string, object?>());
            second.Upsert("two", new Dictionary<string, object?>());
            throw new InvalidOperationException();
        }));

        Assert.Empty(first.GetAll());
        Assert.Empty(second.GetAll());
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
    public void PluginCollectionNamesCannotCollideAcrossPluginIdentities()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var factory = new AppPluginStorageApiFactory(databaseManager);

        var first = factory.ForPlugin("skycd.alpha-beta").OpenCollection("notes");
        first.Upsert("marker", new Dictionary<string, object?> { ["value"] = "private" });

        Assert.Null(factory.ForPlugin("skycd.alpha").OpenCollection("beta-notes").Get("marker"));
        Assert.Null(factory.ForPlugin("skycd-alpha-beta").OpenCollection("notes").Get("marker"));
        Assert.NotNull(factory.ForPlugin("SKYCD.ALPHA-BETA").OpenCollection("NOTES").Get("marker"));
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
            new AppPluginStorageApiFactory(original).ForPlugin(pluginId).OpenCollection("trusted-hosts")
                .Upsert("example.com:22", new Dictionary<string, object?> { ["fingerprint"] = "SHA256:abc" });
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

    private sealed class SettingsCapability(IPluginDatabaseService storage) : IPluginCapability
    {
        public IPluginCollection Hosts { get; } = storage.OpenCollection("trusted-hosts");
    }
}

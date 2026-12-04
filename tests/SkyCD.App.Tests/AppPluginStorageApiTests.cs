using System;
using System.Collections.Generic;
using SkyCD.Couchbase;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Storage;
using SkyCD.SDK.Capabilities.Storage;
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

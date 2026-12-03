using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.OAuth;
using SkyCD.Couchbase;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MagixSnapshotStoreTests
{
    [Fact]
    public async Task SnapshotSurvivesReopeningDatabaseAndSignOutClearsIt()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("app");
        var legacyPath = workspace.GetPath("snapshot");
        var expected = new MagixSnapshot("account", "fingerprint", "test-cookie", DateTimeOffset.UtcNow, ["Test product"]);
        using (var manager = new DatabaseManager())
        {
            using var database = manager.Connect("default", path);
            var configs = new PluginConfigurationStore(new RepositoryManager(manager).For<PluginConfigurationDocument>());
            var store = new MagixSnapshotStore(configs, static () => new ReversibleTestProtector(), legacyPath);
            store.Save(expected, CancellationToken.None);
            Assert.False(File.Exists(legacyPath));
        }

        using var reopened = new DatabaseManager();
        using var reopenedDatabase = reopened.Connect("default", path);
        var reopenedConfigs = new PluginConfigurationStore(
            new RepositoryManager(reopened).For<PluginConfigurationDocument>());
        var reopenedStore = new MagixSnapshotStore(reopenedConfigs, static () => new ReversibleTestProtector(), legacyPath);
        var actual = Assert.IsType<MagixSnapshot>(await reopenedStore.ReadAsync(CancellationToken.None));
        Assert.Equal(expected.BrowserState, actual.BrowserState);
        Assert.Equal(expected.ProductNames, actual.ProductNames);

        reopenedStore.Delete();
        Assert.Null(await reopenedStore.ReadAsync(CancellationToken.None));
    }

    private sealed class ReversibleTestProtector : IOAuthDataProtector
    {
        public byte[] Protect(byte[] plaintext, byte[] purpose) => plaintext.Reverse().ToArray();

        public byte[] Unprotect(byte[] ciphertext, byte[] purpose) => ciphertext.Reverse().ToArray();
    }
}

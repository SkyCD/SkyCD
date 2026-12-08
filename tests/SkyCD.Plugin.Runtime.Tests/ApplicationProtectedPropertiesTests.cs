using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SkyCD.Core.OAuth;
using SkyCD.Core.Storage;
using SkyCD.Couchbase;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class ApplicationProtectedPropertiesTests
{
    [Fact]
    public void StoredPropertyReopensWithThePluginKeyAndCannotBeOpenedUnderADifferentProperty()
    {
        using var workspace = new TestWorkspace();
        string encrypted;
        using (var original = new DatabaseManager())
        {
            original.Connect("default", workspace.Root);
            var service = Create(original, "example.plugin");
            encrypted = Assert.IsType<string>(service.Prepare("snapshot", "session"));
            Assert.True(service.IsPropertyEncrypted(encrypted));
            Assert.DoesNotContain("session", encrypted);
        }

        using var reopened = new DatabaseManager();
        reopened.Connect("default", workspace.Root);
        Assert.Equal("session", Create(reopened, "example.plugin").Parse("snapshot", encrypted));
        Assert.Same(encrypted, Create(reopened, "example.plugin").Parse("another-key", encrypted));
        Assert.Same(encrypted, Create(reopened, "another.plugin").Parse("snapshot", encrypted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacyMagixSnapshotIsMigratedOnce(bool settingsRecordExists)
    {
        const string pluginId = "SkyCD.Plugin.InternetSource.Magix";
        const string property = "skycd.magix_snapshot";
        const string snapshot = """{"AccountId":"account","BrowserState":"cookie"}""";
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var configurations = new PluginConfigurationStore(
            new RepositoryManager(database).For<PluginConfigurationDocument>());
        var legacyPath = workspace.GetPath("snapshot");
        var legacy = new TestProtector().Protect(Encoding.UTF8.GetBytes(snapshot), "SkyCD.Magix.ServiceCenter"u8.ToArray());
        if (settingsRecordExists)
        {
            configurations.SaveSettings(pluginId, new Dictionary<string, string?>
            {
                ["encryptedSnapshot"] = Convert.ToBase64String(legacy)
            });
        }
        else
        {
            File.WriteAllBytes(legacyPath, legacy);
        }

        var storage = new AppPluginStorageApiFactory(database).ForPlugin(pluginId);
        var migration = new MagixSnapshotMigration(storage, () => configurations, () => new TestProtector(), legacyPath);
        var collection = migration.OpenCollection("account");
        var encrypted = collection.Get("current")?.Fields[property];
        var properties = Create(database, pluginId);
        Assert.True(properties.IsPropertyEncrypted(encrypted));
        Assert.Equal(snapshot, properties.Parse(property, encrypted));

        collection.Upsert("current", new Dictionary<string, object?>());
        Assert.False(Assert.IsType<SkyCD.SDK.Capabilities.Storage.PluginDocumentRecord>(
            migration.OpenCollection("account").Get("current")).Fields.ContainsKey(property));
    }

    private static ApplicationProtectedProperties Create(DatabaseManager database, string pluginId) =>
        new(pluginId, () => new AppPluginStorageApiFactory(database).ForPlugin(pluginId), () => new TestProtector());

    private sealed class TestProtector : IOAuthDataProtector
    {
        public byte[] Protect(byte[] plaintext, byte[] purpose) => plaintext.Reverse().ToArray();
        public byte[] Unprotect(byte[] ciphertext, byte[] purpose) => Protect(ciphertext, purpose);
    }
}

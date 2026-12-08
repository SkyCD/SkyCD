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
using SkyCD.Plugin.Runtime.Security;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class MagixSnapshotMigrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacySnapshotIsMigratedUnderTheCurrentCatalogPassword(bool settingsRecordExists)
    {
        const string pluginId = "SkyCD.Plugin.InternetSource.Magix";
        const string property = "skycd.magix_session";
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
        var originalCatalogPassword = CatalogPropertyProtection.CatalogPassword;
        var originalDefaultPassword = CatalogPropertyProtection.DefaultPassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = null;
            CatalogPropertyProtection.DefaultPassword = "different default password";
            Assert.Null(migration.OpenCollection("account").Get("current"));

            CatalogPropertyProtection.CatalogPassword = "catalog password";
            var collection = migration.OpenCollection("account");
            var encrypted = collection.Get("current")?.Fields[property];
            Assert.True(CatalogPropertyProtection.IsEncrypted(encrypted));
            Assert.Equal(snapshot, CatalogPropertyProtection.Read(property, encrypted));

            CatalogPropertyProtection.CatalogPassword = "another catalog password";
            Assert.Same(encrypted, CatalogPropertyProtection.Read(property, encrypted));
            collection.Upsert("current", new Dictionary<string, object?>());
            var signedOut = migration.OpenCollection("account").Get("current");
            Assert.NotNull(signedOut);
            Assert.False(signedOut.Fields.ContainsKey(property));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = originalCatalogPassword;
            CatalogPropertyProtection.DefaultPassword = originalDefaultPassword;
        }
    }

    private sealed class TestProtector : IOAuthDataProtector
    {
        public byte[] Protect(byte[] plaintext, byte[] purpose) => plaintext.Reverse().ToArray();
        public byte[] Unprotect(byte[] ciphertext, byte[] purpose) => Protect(ciphertext, purpose);
    }
}

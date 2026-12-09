using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Core.OAuth;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;

namespace SkyCD.Core.Storage;

internal sealed class MagixSnapshotMigration(IPluginDatabaseService storage, Func<PluginConfigurationStore> settings,
    Func<IOAuthDataProtector> resolveProtector, string legacyPath)
    : IPluginDatabaseService
{
    private const string PluginId = "SkyCD.Plugin.InternetSource.Magix";
    private const string CollectionName = "account";
    private const string RecordId = "current";
    private const string SnapshotKey = "skycd.magix_session";
    private const string LegacyKey = "encryptedSnapshot";
    private static readonly object MigrationGate = new();
    private static readonly string LegacyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Magix", "snapshot");

    public static IPluginDatabaseService Wrap(string pluginId, IPluginDatabaseService storage,
        Func<PluginConfigurationStore> settings) =>
        string.Equals(pluginId, PluginId, StringComparison.OrdinalIgnoreCase)
            ? new MagixSnapshotMigration(storage, settings, OAuthDataProtectorFactory.Create, LegacyPath)
            : storage;

    public IPluginTemporaryCollection CreateTemporaryCollection(string name) => storage.CreateTemporaryCollection(name);

    public IPluginCollection OpenCollection(string name)
    {
        var collection = storage.OpenCollection(name);
        if (name != CollectionName)
        {
            return collection;
        }

        lock (MigrationGate)
        {
            if (CatalogPropertyProtection.CatalogPassword is not null &&
                collection.Get(RecordId) is null)
            {
                Migrate(collection);
            }
        }

        return collection;
    }

    private void Migrate(IPluginCollection collection)
    {
        var encrypted = ReadLegacySnapshot();
        var fields = new Dictionary<string, object?>();
        if (encrypted is not null)
        {
            var plaintext = resolveProtector().Unprotect(encrypted, "SkyCD.Magix.ServiceCenter"u8.ToArray());
            try
            {
                fields[SnapshotKey] = CatalogPropertyProtection.Protect(SnapshotKey, Encoding.UTF8.GetString(plaintext));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        collection.Upsert(RecordId, fields);
    }

    private byte[]? ReadLegacySnapshot()
    {
        if (settings().GetSettings(PluginId).TryGetValue(LegacyKey, out var saved))
        {
            return string.IsNullOrEmpty(saved) ? null : Convert.FromBase64String(saved);
        }

        return File.Exists(legacyPath) ? File.ReadAllBytes(legacyPath) : null;
    }
}

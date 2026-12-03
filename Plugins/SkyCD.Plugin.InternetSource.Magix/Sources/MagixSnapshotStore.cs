using System.Security.Cryptography;
using System.Text.Json;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.OAuth;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.Runtime.Configuration;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class MagixSnapshotStore(PluginConfigurationStore store, Func<IOAuthDataProtector> createProtector,
    string legacyPath)
{
    private const string PluginId = "SkyCD.Plugin.InternetSource.Magix";
    private const string SnapshotKey = "encryptedSnapshot";
    private static readonly byte[] Purpose = "SkyCD.Magix.ServiceCenter"u8.ToArray();
    private static readonly string LegacyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Magix", "snapshot");

    public MagixSnapshotStore() : this(ServiceProvider.Resolve<PluginConfigurationStore>(),
        OAuthDataProtectorFactory.Create, LegacyPath)
    {
    }

    public async Task<MagixSnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] encrypted;
        if (store.GetSettings(PluginId).TryGetValue(SnapshotKey, out var snapshot))
        {
            if (string.IsNullOrEmpty(snapshot))
            {
                return null;
            }

            encrypted = Convert.FromBase64String(snapshot);
        }
        else
        {
            if (!File.Exists(legacyPath))
            {
                return null;
            }

            encrypted = await File.ReadAllBytesAsync(legacyPath, cancellationToken);
        }

        var plaintext = createProtector().Unprotect(encrypted, Purpose);
        try
        {
            return JsonSerializer.Deserialize<MagixSnapshot>(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void Save(MagixSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        try
        {
            var encrypted = createProtector().Protect(plaintext, Purpose);
            cancellationToken.ThrowIfCancellationRequested();
            SaveEncrypted(Convert.ToBase64String(encrypted));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void Delete() => SaveEncrypted(string.Empty);

    private void SaveEncrypted(string snapshot) =>
        store.SaveSettings(PluginId, new Dictionary<string, string?> { [SnapshotKey] = snapshot });
}

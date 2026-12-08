using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Core.OAuth;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Core.Storage;

internal sealed class ApplicationProtectedProperties(string pluginId, Func<IPluginDataStorage> storage,
    Func<IOAuthDataProtector>? resolveProtector = null) : IEncryptedPropertyService
{
    private static readonly object KeyGate = new();
    private const string KeyRecord = "key";
    private const string WrappedKey = "wrapped";
    private string? password;

    public bool IsPropertyEncrypted(object? value) => CatalogPropertyProtection.IsEncrypted(value);

    public object? Prepare(string propertyName, object? value) => value is null || IsPropertyEncrypted(value)
        ? value
        : CatalogPropertyProtection.RunWithPassword(GetPassword(create: true)!, propertyName,
            () => CatalogPropertyProtection.Properties.Prepare(propertyName, value));

    public object? Parse(string propertyName, object? value) => IsPropertyEncrypted(value) && GetPassword(create: false) is { } key
        ? CatalogPropertyProtection.RunWithPassword(key, propertyName,
            () => CatalogPropertyProtection.Properties.Parse(propertyName, value))
        : value;

    private string? GetPassword(bool create)
    {
        lock (KeyGate)
        {
            if (password is not null)
            {
                return password;
            }

            var collection = storage().OpenCollection("protected-properties");
            var purpose = Encoding.UTF8.GetBytes($"SkyCD.PluginData.ProtectedProperties:{pluginId}");
            var existing = collection.Get(KeyRecord);
            if (existing is null && !create)
            {
                return null;
            }

            var protector = resolveProtector?.Invoke() ?? OAuthDataProtectorFactory.Create();
            var key = existing is null
                ? RandomNumberGenerator.GetBytes(32)
                : protector.Unprotect(Convert.FromBase64String((string)existing.Fields[WrappedKey]!), purpose);
            try
            {
                if (existing is null)
                {
                    var wrapped = Convert.ToBase64String(protector.Protect(key, purpose));
                    collection.Upsert(KeyRecord, new Dictionary<string, object?> { [WrappedKey] = wrapped });
                }

                return password = Convert.ToBase64String(key);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }
}

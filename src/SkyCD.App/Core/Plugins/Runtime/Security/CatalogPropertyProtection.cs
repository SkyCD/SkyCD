using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.SDK.Database.Catalog.Properties.Security;

namespace SkyCD.Plugin.Runtime.Security;

/// <summary>Protects catalog property values while keeping the password in the host.</summary>
public static class CatalogPropertyProtection
{
    private static readonly EncryptedPropertyService Service = EncryptedPropertyService.Instance;
    private static string? defaultPassword;
    private static string? catalogPassword;
    private static string? nextSavePassword;

    public static string? DefaultPassword
    {
        get => Volatile.Read(ref defaultPassword);
        set => Volatile.Write(ref defaultPassword, value);
    }

    public static string? CatalogPassword
    {
        get => Volatile.Read(ref catalogPassword);
        set => Volatile.Write(ref catalogPassword, value);
    }

    public static string? NextSavePassword
    {
        get => Volatile.Read(ref nextSavePassword);
        set => Volatile.Write(ref nextSavePassword, value);
    }

    internal static void UseCatalogPassword(string? password) =>
        Interlocked.CompareExchange(ref catalogPassword, password, null);

    public static async Task<T> RunForPropertiesAsync<T>(IEnumerable<string> names, Func<Task<T>> action)
    {
        var password = CatalogPassword ?? DefaultPassword;
        if (password is null)
        {
            return await action();
        }

        var result = await RunWithPasswordAsync(password, names, action);
        UseCatalogPassword(password);
        return result;
    }

    private static async Task<T> RunWithPasswordAsync<T>(string password, IEnumerable<string> names, Func<Task<T>> action)
    {
        using var operation = Service.Begin(password, new HashSet<string>(names, StringComparer.OrdinalIgnoreCase));
        return await action();
    }

    public static Task<T> RunForPluginPropertiesAsync<T>(IHasSecretProperties? plugin, Func<Task<T>> action) =>
        plugin is not null && CatalogPassword is { } password
            ? RunWithPasswordAsync(password, plugin.SecretPropertiesNames, action)
            : action();

    public const string EnvelopePrefix = EncryptedPropertyService.Prefix;

    public static bool IsEncrypted(object? value) => Service.IsPropertyEncrypted(value);

    public static bool ContainsEncryptedField(string name, object? value) =>
        ContainsEncryptedField(name, value, catalogScope: false);

    public static bool ContainsEncryptedCatalogField(string name, object? value) =>
        ContainsEncryptedField(name, value, catalogScope: true);

    private static bool ContainsEncryptedField(string name, object? value, bool catalogScope) =>
        IsEncrypted(value) || CatalogObjectProtection.MatchesField(name, value, (_, field) => IsEncrypted(field),
            catalogScope: catalogScope);

    public static bool HasPlaintextSecretField(string name, object? value, IReadOnlySet<string> secretNames) =>
        CatalogObjectProtection.MatchesField(name, value, (path, field) =>
            secretNames.Contains(path) && field is not null &&
            !IsEncrypted(field));

    public static bool HasPlaintextCatalogSecretField(string name, object? value,
        IReadOnlySet<string> secretNames) =>
        CatalogObjectProtection.MatchesField(name, value, (path, field) =>
            secretNames.Contains(path) && field is not null &&
            !IsEncrypted(field), catalogScope: true);

    public static PropertiesCollection ProtectCatalogProperties(PropertiesCollection properties,
        IReadOnlySet<string>? secretNames)
    {
        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, secretNames ?? new HashSet<string>());
        PropertiesCollection? protectedProperties = null;
        foreach (var (name, value) in properties)
        {
            var hasBaseline = properties.TryGetOriginalStoredValue(name, out var baseline);
            var protectedValue = Service.PrepareCatalogScopeProperty(name, value, hasBaseline, baseline);
            if (!ReferenceEquals(protectedValue, value))
            {
                protectedProperties ??= new PropertiesCollection(properties);
                protectedProperties[name] = protectedValue;
            }
        }

        if (protectedProperties is not null)
        {
            UseCatalogPassword(password);
        }

        return protectedProperties ?? properties;
    }

    public static CatalogPropertiesDocument ProtectCatalogPropertiesForStorage(CatalogPropertiesDocument document,
        IReadOnlySet<string>? secretNames)
    {
        var protectedProperties = ProtectCatalogProperties(document.Properties, secretNames);
        return ReferenceEquals(protectedProperties, document.Properties)
            ? document
            : document.WithStorageProperties(protectedProperties);
    }

    public static CatalogDocument ProtectCatalogItemForStorage(CatalogDocument document,
        IReadOnlySet<string>? secretNames)
    {
        if (secretNames is null || secretNames.Count == 0)
        {
            return document;
        }

        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, secretNames);
        PropertiesCollection? protectedProperties = null;
        foreach (var (name, value) in document.Properties)
        {
            var hasBaseline = document.Properties.TryGetOriginalStoredValue(name, out var baseline);
            var protectedValue = Service.PrepareCatalogProperty(name, value, hasBaseline, baseline);
            if (!ReferenceEquals(protectedValue, value))
            {
                protectedProperties ??= new PropertiesCollection(document.Properties);
                protectedProperties[name] = protectedValue;
            }
        }

        if (protectedProperties is not null)
        {
            UseCatalogPassword(password);
        }

        return protectedProperties is null
            ? document
            : document.WithStorageProperties(protectedProperties);
    }

    public static object? ReadPublicObjectFields(string name, object? value, IReadOnlySet<string>? secretNames) =>
        ReadPublicObjectFields(name, value, secretNames, catalogScope: false);

    public static object? ReadPublicCatalogObjectFields(string name, object? value,
        IReadOnlySet<string>? secretNames) =>
        ReadPublicObjectFields(name, value, secretNames, catalogScope: true);

    private static object? ReadPublicObjectFields(string name, object? value, IReadOnlySet<string>? secretNames,
        bool catalogScope) =>
        CatalogObjectProtection.RemoveFields(name, value, (path, field) => IsEncrypted(field) ||
            secretNames is not null && secretNames.Contains(path), catalogScope: catalogScope);

    public static object? ReadObjectFields(string name, object? value) =>
        ReadObjectFields(name, value, catalogScope: false);

    public static object? ReadCatalogObjectFields(string name, object? value) =>
        ReadObjectFields(name, value, catalogScope: true);

    private static object? ReadObjectFields(string name, object? value, bool catalogScope)
    {
        if (CatalogPassword is not { } password ||
            !CatalogObjectProtection.MatchesField(name, value, (_, field) => IsEncrypted(field),
                catalogScope: catalogScope))
        {
            return value;
        }

        using var operation = Service.Begin(password, new HashSet<string>());
        return CatalogObjectProtection.Transform(name, value, Service.Parse, catalogScope: catalogScope);
    }

    public static bool CanUnlock(IEnumerable<KeyValuePair<string, object?>> properties, string? password,
        CancellationToken cancellationToken = default) =>
        CanUnlock(properties, password, catalogScope: false, cancellationToken: cancellationToken);

    public static bool CanUnlockCatalog(IEnumerable<KeyValuePair<string, object?>> properties, string? password,
        CancellationToken cancellationToken = default) =>
        CanUnlock(properties, password, catalogScope: true, cancellationToken: cancellationToken);

    private static bool CanUnlock(IEnumerable<KeyValuePair<string, object?>> properties, string? password,
        bool catalogScope, CancellationToken cancellationToken)
    {
        using var operation = Service.Begin(password, new HashSet<string>());
        foreach (var (name, value) in properties)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsLocked(name, value) ||
                CatalogObjectProtection.MatchesField(name, value, IsLocked, catalogScope: catalogScope))
            {
                return false;
            }
        }

        return true;

        static bool IsLocked(string path, object? value) =>
            IsEncrypted(value) && ReferenceEquals(Service.Parse(path, value), value);
    }

    public static object? Read(string name, object? value)
    {
        if (!IsEncrypted(value))
        {
            return value;
        }

        using var operation = Service.Begin(CatalogPassword, new HashSet<string>());
        return Service.Parse(name, value);
    }

    public static object? ProtectObject(string name, object? value, IReadOnlySet<string> secretNames) =>
        ProtectObject(name, value, secretNames, catalogScope: false);

    public static object? ProtectCatalogObject(string name, object? value, IReadOnlySet<string> secretNames) =>
        ProtectObject(name, value, secretNames, catalogScope: true);

    private static object? ProtectObject(string name, object? value, IReadOnlySet<string> secretNames,
        bool catalogScope)
    {
        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, secretNames);
        var protectedValue = catalogScope
            ? Service.PrepareCatalogScopeProperty(name, value)
            : Service.PrepareCatalogProperty(name, value);
        if (!ReferenceEquals(protectedValue, value))
        {
            UseCatalogPassword(password);
        }

        return protectedValue;
    }

    public static string Protect(string name, string value)
    {
        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name });
        var protectedValue = (string)Service.Prepare(name, value)!;
        UseCatalogPassword(password);
        return protectedValue;
    }
}

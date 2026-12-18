using System.Text.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Sources;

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
        IsEncrypted(value) || CatalogObjectProtection.MatchesField(name, value, (_, field) => IsEncrypted(field));

    public static bool HasPlaintextSecretField(string name, object? value, IReadOnlySet<string> secretNames) =>
        CatalogObjectProtection.MatchesField(name, value, (path, field) =>
            secretNames.Contains(path) && field is not null &&
            !IsEncrypted(field));

    public static object? ReadPublicObjectFields(string name, object? value, IReadOnlySet<string>? secretNames) =>
        CatalogObjectProtection.RemoveFields(name, value, (path, field) => IsEncrypted(field) ||
            secretNames is not null && secretNames.Contains(path));

    public static object? ReadObjectFields(string name, object? value)
    {
        if (CatalogPassword is not { } password ||
            !CatalogObjectProtection.MatchesField(name, value, (_, field) => IsEncrypted(field)))
        {
            return value;
        }

        using var operation = Service.Begin(password, new HashSet<string>());
        return CatalogObjectProtection.Transform(name, value, Service.Parse);
    }

    public static bool CanUnlock(IEnumerable<KeyValuePair<string, object?>> properties, string? password,
        CancellationToken cancellationToken = default)
    {
        using var operation = Service.Begin(password, new HashSet<string>());
        foreach (var (name, value) in properties)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsLocked(name, value) || CatalogObjectProtection.MatchesField(name, value, IsLocked))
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

    public static object? ProtectObject(string name, object? value, IReadOnlySet<string> secretNames)
    {
        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, secretNames);
        var storageValue = value is ILiveSourceConfigurationModel model ? CatalogObjectProtection.JsonFields(JsonSerializer.SerializeToElement(model, model.GetType(), JsonSerializerOptions.Web)) : value;
        var protectedValue = Service.PrepareCatalogProperty(name, storageValue);
        if (!ReferenceEquals(protectedValue, storageValue))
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

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities;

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

    public static Task<T> RunForAccountAsync<T>(IAccountSession session, Func<Task<T>> action) =>
        RunForPluginPropertiesAsync(session as IHasSecretProperties, action);

    public static Task<T> RunForPluginPropertiesAsync<T>(IHasSecretProperties? plugin, Func<Task<T>> action) =>
        plugin is not null && CatalogPassword is { } password
            ? RunWithPasswordAsync(password, plugin.SecretPropertiesNames, action)
            : action();

    public static Task RunForAccountAsync(IAccountSession session, Func<Task> action) =>
        RunForAccountAsync(session, async () =>
        {
            await action();
            return true;
        });

    public static bool IsEncrypted(object? value) => Service.IsPropertyEncrypted(value);

    public static bool CanUnlock(IEnumerable<KeyValuePair<string, object?>> properties, string? password,
        CancellationToken cancellationToken = default)
    {
        using var operation = Service.Begin(password, new HashSet<string>());
        foreach (var (name, value) in properties)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsEncrypted(value) && ReferenceEquals(Service.Parse(name, value), value))
            {
                return false;
            }
        }

        return true;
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

    public static string Protect(string name, string value)
    {
        var password = CatalogPassword ?? DefaultPassword;
        using var operation = Service.Begin(password, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name });
        var protectedValue = (string)Service.Prepare(name, value)!;
        UseCatalogPassword(password);
        return protectedValue;
    }
}

using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using SkyCD.Core.Security;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private static readonly byte[] CatalogPasswordPurpose = "SkyCD.CatalogProtection.DefaultPassword"u8.ToArray();
    private Task<bool>? unlockCatalogTask;

    private static string ProtectCatalogPassword(string password)
    {
        var plaintext = Encoding.UTF8.GetBytes(password);
        try
        {
            return Convert.ToBase64String(LocalDataProtectorFactory.Create().Protect(plaintext, CatalogPasswordPurpose));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void LoadCatalogPassword(AppOptionsDocument options)
    {
        CatalogPropertyProtection.DefaultPassword = null;
        if (options.ProtectedCatalogPassword is not { Length: > 0 } saved)
        {
            return;
        }

        try
        {
            var plaintext = LocalDataProtectorFactory.Create().Unprotect(Convert.FromBase64String(saved),
                CatalogPasswordPurpose);
            try
            {
                CatalogPropertyProtection.DefaultPassword = Encoding.UTF8.GetString(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning("Could not retrieve the catalog password ({ExceptionType}).", exception.GetType().Name);
        }
    }

    private static KeyValuePair<string, object?>[] GetProtectedProperties(IEnumerable<CatalogDocument> entries) =>
        entries.SelectMany(entry => entry.Properties).Where(property => CatalogPropertyProtection.IsEncrypted(property.Value))
            .ToArray();

    private async Task<string?> RequestCatalogPasswordAsync(KeyValuePair<string, object?>[] properties, string? initialPassword)
    {
        if (await Task.Run(() => CatalogPropertyProtection.CanUnlock(properties, initialPassword)))
        {
            return initialPassword;
        }

        var prompt = initialPassword is null ? AppUiKeys.CatalogPasswordPrompt : AppUiKeys.CatalogPasswordRetry;
        while (true)
        {
            var password = await new CatalogPasswordWindow(AppUiKeys.CatalogPasswordTitle, prompt, AppUiKeys.CatalogPasswordUnlock)
                .ShowDialog<string?>(this);
            if (password is null || await Task.Run(() => CatalogPropertyProtection.CanUnlock(properties, password)))
            {
                return password;
            }

            prompt = AppUiKeys.CatalogPasswordRetry;
        }
    }

    private async Task<bool> EnsureCatalogPasswordAsync(Window? owner = null)
    {
        if ((CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword) is not null)
        {
            return true;
        }

        var password = await new CatalogPasswordWindow(AppUiKeys.CatalogPasswordTitle,
            AppUiKeys.CatalogPasswordSetPrompt, UiKeys.Save).ShowDialog<string?>(owner ?? this);
        if (password is null)
        {
            return false;
        }

        var options = LoadAppOptions();
        options.ProtectedCatalogPassword = ProtectCatalogPassword(password);
        SaveAppOptions(options);
        CatalogPropertyProtection.DefaultPassword = password;
        return true;
    }

    private async Task<bool> EnsureActiveCatalogPasswordAsync(Window? owner = null)
    {
        if (!await EnsureCatalogPasswordAsync(owner))
        {
            return false;
        }

        CatalogPropertyProtection.CatalogPassword ??= CatalogPropertyProtection.DefaultPassword;
        return true;
    }

    private Task<bool> UnlockCatalogAsync(MainWindowViewModel vm) =>
        unlockCatalogTask is { IsCompleted: false } pending ? pending : unlockCatalogTask = UnlockCurrentCatalogAsync(vm);

    private async Task<bool> UnlockCurrentCatalogAsync(MainWindowViewModel vm)
    {
        if (!vm.HasLockedCatalogProperties)
        {
            return true;
        }

        var password = await RequestCatalogPasswordAsync(GetProtectedProperties(vm.GetAllCatalogEntries()),
            CatalogPropertyProtection.DefaultPassword);
        if (!ReferenceEquals(DataContext, vm) || password is null)
        {
            return false;
        }

        CatalogPropertyProtection.CatalogPassword = password;
        vm.HasLockedCatalogProperties = false;
        return true;
    }
}

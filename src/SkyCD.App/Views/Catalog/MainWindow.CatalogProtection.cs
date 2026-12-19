using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private Task<bool>? unlockCatalogTask;

    private static ValueTask SaveCatalogPasswordAsync(string password) =>
        CatalogPasswordStore.Open().SetAsync(CatalogPasswordStore.Key, password);

    private void LoadCatalogPassword()
    {
        CatalogPropertyProtection.DefaultPassword = null;
        try
        {
            CatalogPropertyProtection.DefaultPassword = Task.Run(() =>
                CatalogPasswordStore.Open().GetAsync(CatalogPasswordStore.Key).AsTask()).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            logger.LogWarning("Could not retrieve the catalog password ({ExceptionType}).", exception.GetType().Name);
        }
    }

    private static KeyValuePair<string, object?>[] GetProtectedProperties(IEnumerable<CatalogDocument> entries) =>
        entries.SelectMany(entry => entry.Properties).Where(property => CatalogPropertyProtection.ContainsEncryptedField(property.Key, property.Value))
            .ToArray();

    private static KeyValuePair<string, object?>[] GetProtectedCatalogProperties(
        IEnumerable<KeyValuePair<string, object?>> properties) =>
        properties.Where(property => CatalogPropertyProtection.ContainsEncryptedCatalogField(property.Key, property.Value))
            .ToArray();

    private async Task<string?> RequestCatalogPasswordAsync(KeyValuePair<string, object?>[] properties,
        string? initialPassword, KeyValuePair<string, object?>[]? catalogProperties = null)
    {
        bool CanUnlock(string? password) =>
            CatalogPropertyProtection.CanUnlock(properties, password) &&
            CatalogPropertyProtection.CanUnlockCatalog(catalogProperties ?? [], password);

        if (await Task.Run(() => CanUnlock(initialPassword)))
        {
            return initialPassword;
        }

        var prompt = initialPassword is null ? AppUiKeys.CatalogPasswordPrompt : AppUiKeys.CatalogPasswordRetry;
        while (true)
        {
            var password = await new CatalogPasswordWindow(AppUiKeys.CatalogPasswordTitle, prompt, AppUiKeys.CatalogPasswordUnlock)
                .ShowDialog<string?>(this);
            if (password is null || await Task.Run(() => CanUnlock(password)))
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

        await SaveCatalogPasswordAsync(password);
        CatalogPropertyProtection.DefaultPassword = password;
        return true;
    }

    internal async Task<bool> EnsureActiveCatalogPasswordAsync(Window? owner = null)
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

        var catalogProperties = openCatalogState.PropertiesRepository?.ReadProperties();
        var password = await RequestCatalogPasswordAsync(GetProtectedProperties(vm.GetAllCatalogEntries()),
            CatalogPropertyProtection.DefaultPassword,
            catalogProperties is null ? null : GetProtectedCatalogProperties(catalogProperties));
        if (!ReferenceEquals(DataContext, vm) || password is null)
        {
            return false;
        }

        CatalogPropertyProtection.CatalogPassword = password;
        vm.HasLockedCatalogProperties = false;
        return true;
    }
}

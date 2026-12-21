using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Sources.Live.Configuration;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel
{
    private CancellationTokenSource? liveInternetSetupLifetime;
    private Task<bool>? liveInternetSetupTask;
    private ILiveSourceConfigurationArea? liveInternetSetupPage;

    [ObservableProperty] private object? liveInternetSetupContent;
    [ObservableProperty] private string? liveInternetSetupMessage;

    internal ILiveSourceConfigurationModel? AcceptedLiveInternetSettings { get; private set; }

    private void RefreshLiveInternetSetup()
    {
        ReleaseLiveInternetSetup();
        AcceptedLiveInternetSettings = null;
        LiveInternetSetupMessage = null;

        if (isDisposed || !IsSourceInternet ||
            selectedLiveInternetSource is not { } selection)
        {
            return;
        }

        liveInternetSetupLifetime = new CancellationTokenSource();
        liveInternetSetupTask = LoadLiveInternetSetupAsync(selection, liveInternetSetupLifetime.Token);
    }

    private async Task<bool> LoadLiveInternetSetupAsync(AddToListInternetSource selection, CancellationToken token)
    {
        ILiveSourceConfigurationArea? page = null;
        try
        {
            var parentId = IsTargetSelectedFolder
                ? TargetParentId : null;
            page = await CatalogPropertyProtection.RunForPluginPropertiesAsync(
                selection.LiveSource as IHasSecretProperties,
                () => selection.LiveSource.CreateConfigurationAreaAsync(selection.FolderType, CatalogPath, parentId, null, token));
            token.ThrowIfCancellationRequested();
            if (page is null)
            {
                LiveInternetSetupMessage = LocalizationService.Current.Format(TextKeys.PluginConfigurationPageUnavailable, selection.DisplayName);
                return false;
            }

            if (page.Content is not Control view || view is Window)
            {
                LiveInternetSetupMessage = LocalizationService.Current.Format(
                    TextKeys.PluginConfigurationPageNotEmbeddable, selection.DisplayName);
                return false;
            }

            liveInternetSetupPage = page;
            LiveInternetSetupContent = view;
            page = null;
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
            {
                LiveInternetSetupMessage = LocalizationService.Current.Format(
                    TextKeys.PluginConfigurationPageUnavailable, selection.DisplayName);
            }

            return false;
        }
        finally
        {
            DisposeSourceSetupPage(page);
        }
    }

    private async Task<bool> AcceptLiveInternetSetupAsync()
    {
        var pending = liveInternetSetupTask;
        if (pending is null || !await pending || !ReferenceEquals(pending, liveInternetSetupTask) ||
            selectedLiveInternetSource is not { } selection || liveInternetSetupLifetime is not { } lifetime)
        {
            return false;
        }

        if (liveInternetSetupPage is not { } page)
        {
            return false;
        }

        var token = lifetime.Token;
        try
        {
            var protectedSource = selection.LiveSource as IHasSecretProperties;
            if (protectedSource is { SecretPropertiesNames.Length: > 0 } &&
                PrepareCatalogSignInAsync is { } prepare && !await prepare())
            {
                return false;
            }

            var valid = await CatalogPropertyProtection.RunForPluginPropertiesAsync(protectedSource,
                () => page.ValidateAsync(token));
            token.ThrowIfCancellationRequested();
            if (!valid) return false;
            AcceptedLiveInternetSettings = await CatalogPropertyProtection.RunForPluginPropertiesAsync(protectedSource,
                () => Task.FromResult(page.Configuration));
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
            {
                LiveInternetSetupMessage = LocalizationService.Current.Format(
                    TextKeys.PluginConfigurationRejected, selection.DisplayName);
            }

            return false;
        }
    }

    private void ReleaseLiveInternetSetup()
    {
        var lifetime = liveInternetSetupLifetime;
        liveInternetSetupLifetime = null;
        liveInternetSetupTask = null;
        try { lifetime?.Cancel(); }
        catch (Exception) { /* A plugin cancellation callback must not prevent cleanup. */ }
        LiveInternetSetupContent = null;
        DisposeSourceSetupPage(liveInternetSetupPage);
        liveInternetSetupPage = null;
        lifetime?.Dispose();
    }
}

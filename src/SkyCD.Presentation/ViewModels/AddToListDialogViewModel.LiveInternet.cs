using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel
{
    private CancellationTokenSource? liveInternetSetupLifetime;
    private Task<bool>? liveInternetSetupTask;
    private PluginConfigurationPage? liveInternetSetupPage;

    public bool IsLiveInternetSource => SourceMode == AddToListSourceMode.LiveInternet;

    [ObservableProperty] private object? liveInternetSetupContent;
    [ObservableProperty] private string? liveInternetSetupMessage;

    internal IReadOnlyDictionary<string, string?> AcceptedLiveInternetSettings { get; private set; } =
        ReadOnlyDictionary<string, string?>.Empty;

    private void RefreshLiveInternetSetup()
    {
        ReleaseLiveInternetSetup();
        AcceptedLiveInternetSettings = ReadOnlyDictionary<string, string?>.Empty;
        LiveInternetSetupMessage = null;

        if (isDisposed || !IsLiveInternetSource ||
            selectedLiveInternetSource is not { LiveSource: not null, FolderType: not null } selection)
        {
            return;
        }

        liveInternetSetupLifetime = new CancellationTokenSource();
        liveInternetSetupTask = LoadLiveInternetSetupAsync(selection, liveInternetSetupLifetime.Token);
    }

    private async Task<bool> LoadLiveInternetSetupAsync(AddToListInternetSource selection, CancellationToken token)
    {
        PluginConfigurationPage? page = null;
        try
        {
            var parentId = IsTargetSelectedFolder && TargetParentId != DropDestination.LibraryRootId
                ? TargetParentId : null;
            page = await CatalogPropertyProtection.RunForPluginPropertiesAsync(
                selection.LiveSource as IHasSecretProperties,
                () => selection.LiveSource!.GetFormFieldsForCreateAsync(selection.FolderType!, CatalogPath, parentId, token));
            token.ThrowIfCancellationRequested();
            if (page is null)
            {
                return true;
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
            return true;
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

            var result = await CatalogPropertyProtection.RunForPluginPropertiesAsync(protectedSource,
                () => page.AcceptAsync(token));
            token.ThrowIfCancellationRequested();
            if (!result.Success || result.Canceled)
            {
                LiveInternetSetupMessage = result.Error ?? LocalizationService.Current.Format(
                    result.Canceled ? TextKeys.PluginConfigurationCanceled : TextKeys.PluginConfigurationRejected,
                    selection.DisplayName);
                return false;
            }

            AcceptedLiveInternetSettings = new Dictionary<string, string?>(result.Settings);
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

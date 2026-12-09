using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using Microsoft.Extensions.Logging;
using SkyCD.Core.BackgroundServices;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.InternetSources;

public sealed class InternetSourceRefreshService(
    Func<MainWindowViewModel?> activeCatalog,
    PluginManager pluginManager,
    ILogger<InternetSourceRefreshService> logger,
    CatalogServiceHost? catalogService = null) : IAppBackgroundService
{
    private static readonly HttpClient AssetClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim refreshGate = new(1);
    private Task? schedule;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        schedule = RunScheduleAsync(lifetime.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        if (schedule is { } running)
        {
            await running.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        await refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        refreshGate.Release();
        lifetime.Dispose();
    }

    private async Task RunScheduleAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!NetworkAvailability.Current.IsOnline)
                {
                    continue;
                }

                try
                {
                    await Dispatcher.UIThread.InvokeAsync<Task>(() => RefreshAsync(),
                        DispatcherPriority.Background, cancellationToken).GetTask().Unwrap().ConfigureAwait(false);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Scheduled Internet source refresh failed.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    public async Task RefreshAsync(string? requestedId = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        var connectionLost = NetworkAvailability.Current.ConnectionLost;
        if (connectionLost.IsCancellationRequested)
        {
            if (requestedId is not null && activeCatalog() is { } catalog)
            {
                catalog.StatusText = LocalizationService.Current.Get(TextKeys.NetworkOffline);
            }
            return;
        }

        if (schedule is null || lifetime.IsCancellationRequested ||
            activeCatalog() is not { IsCatalogLoading: false, HasLockedCatalogProperties: false } vm || !refreshGate.Wait(0))
        {
            return;
        }

        using var refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, connectionLost);
        var cancellationToken = refreshCancellation.Token;
        var catalogPath = vm.CurrentCatalogPath;
        bool IsSameCatalog() => !cancellationToken.IsCancellationRequested && ReferenceEquals(activeCatalog(), vm) &&
            !vm.IsCatalogLoading && !vm.HasLockedCatalogProperties && vm.CurrentCatalogPath == catalogPath;

        try
        {
            if (requestedId is null && catalogService is not null)
            {
                await catalogService.RefreshDueSourcesAsync(App.GetLiveSources(pluginManager),
                    DateTimeOffset.UtcNow, cancellationToken);
                if (!IsSameCatalog())
                {
                    return;
                }
            }

            var candidates = requestedId is null
                ? vm.GetAllCatalogEntries().Where(folder => InternetSourceRefreshSettings.IsDue(folder, DateTimeOffset.UtcNow))
                    .Select(folder => folder.Id).ToArray()
                : [requestedId];
            foreach (var id in candidates)
            {
                if (!IsSameCatalog())
                {
                    break;
                }

                if (vm.GetInternetSource(id) is not { } folder || !InternetSourceRefreshSettings.IsAccount(folder) ||
                    (requestedId is null && !InternetSourceRefreshSettings.IsDue(folder, DateTimeOffset.UtcNow)))
                {
                    continue;
                }

                logger.LogInformation("Refreshing internet source {SourceId}.", id);
                var attempt = DateTimeOffset.UtcNow;
                IReadOnlyList<CatalogDocument>? result = null;
                string? error;
                try
                {
                    result = await ReadRefreshedAccountAsync(folder, cancellationToken);
                    error = result is null ? LocalizationService.Current.Get(UiKeys.InternetSourceSignInRequired) : null;
                    if (result is null)
                    {
                        logger.LogWarning("Internet source {SourceId} requires sign-in before it can refresh.", id);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || requestedId is not null)
                {
                    logger.LogInformation("Refresh of internet source {SourceId} was canceled.", id);
                    break;
                }
                catch (RemoteAuthenticationException) when (InternetSourceRefreshSettings.IsAccountConnection(folder))
                {
                    error = LocalizationService.Current.Get(UiKeys.InternetSourceSignInRequired);
                }
                catch (Exception exception)
                {
                    logger.LogWarning("Refresh of internet source {SourceId} failed: {Error}.",
                        id, SecretSanitizer.Sanitize(exception.ToString()));
                    error = LocalizationService.Current.Get(UiKeys.InternetSourceRefreshFailed);
                }

                if (IsSameCatalog())
                {
                    vm.CompleteInternetSourceRefresh(folder, attempt, result, error);
                    if (error is null)
                    {
                        logger.LogInformation("Refreshed internet source {SourceId} with {DocumentCount} documents.",
                            id, result?.Count ?? 0);
                    }

                    if (requestedId is not null && error is not null)
                    {
                        vm.StatusText = error;
                    }
                }
                else
                {
                    logger.LogInformation("Refresh results for internet source {SourceId} were discarded because the active catalog changed or the refresh was canceled.", id);
                }
            }
        }
        finally
        {
            refreshGate.Release();
        }
    }

    private async Task<IReadOnlyList<CatalogDocument>?> ReadRefreshedAccountAsync(
        CatalogDocument folder, CancellationToken cancellationToken)
    {
        var account = CatalogAccountReader.ReadAccountFolders([folder]).Single();
        foreach (var session in pluginManager.GetCapabilities<IAccountSession>())
        {
            AccountSessionStatus status;
            try
            {
                status = await CatalogPropertyProtection.RunForAccountAsync(session,
                    () => session.GetStatusAsync(cancellationToken));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogDebug("Could not read the status of account provider {Provider}: {Error}.",
                    session.GetType().FullName, SecretSanitizer.Sanitize(exception.ToString()));
                continue;
            }
            if (!MatchesAccount(status))
            {
                continue;
            }

            status = await CatalogPropertyProtection.RunForAccountAsync(session, async () =>
            {
                await session.SyncAsync(cancellationToken);
                return await session.GetStatusAsync(cancellationToken);
            });
            if (!MatchesAccount(status))
            {
                return null;
            }

            return AccountCatalogBuilder.BuildDocuments(AccountCatalogBuilder.BuildPlan(status), folder.ParentId);
        }

        return null;

        bool MatchesAccount(AccountSessionStatus status) => status.IsConnected &&
            string.Equals(status.ProviderId, account.ProviderId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(status.AccountId, account.AccountKey, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task CopyInternetSourceFileAsync(
        InternetSourceFile file, Stream destination, CancellationToken cancellationToken)
    {
        var uri = InternetSourceFile.GetMagixDownloadUri(file.Address)
            ?? throw new RemoteSchemeNotSupportedException("https");
        using var response = await AssetClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    internal static bool NeedsCatalogPassword(CatalogDocument? folder) =>
        folder is not null && InternetSourceRefreshSettings.IsAccount(folder) &&
        InternetSourceRefreshSettings.ReadEncryptedConnection(folder.Properties) is not null &&
        CatalogPropertyProtection.CatalogPassword is null;
}

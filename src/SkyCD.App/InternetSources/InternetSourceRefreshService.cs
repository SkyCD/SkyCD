using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using Microsoft.Extensions.Logging;
using SkyCD.Core.BackgroundServices;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.InternetSources;

public sealed class InternetSourceRefreshService(
    Func<MainWindowViewModel?> activeCatalog,
    PluginManager pluginManager,
    ILogger<InternetSourceRefreshService> logger,
    Func<CatalogServiceHost?> resolveCatalogService) : IAppBackgroundService
{
    private static readonly HttpClient AssetClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

    private readonly CancellationTokenSource lifetime = new();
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

    private async Task RefreshAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        var connectionLost = NetworkAvailability.Current.ConnectionLost;
        if (connectionLost.IsCancellationRequested || lifetime.IsCancellationRequested ||
            activeCatalog() is not { IsCatalogLoading: false, HasLockedCatalogProperties: false } ||
            resolveCatalogService() is not { } catalogService)
        {
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, connectionLost);
        try
        {
            await catalogService.RefreshDueSourcesAsync(App.GetLiveSources(pluginManager),
                DateTimeOffset.UtcNow, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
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
}

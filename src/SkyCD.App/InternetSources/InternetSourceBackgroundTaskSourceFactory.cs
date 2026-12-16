using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Services;

namespace SkyCD.App.InternetSources;

internal sealed class InternetSourceBackgroundTaskSourceFactory(
    Func<MainWindowViewModel?> activeCatalog,
    PluginManager pluginManager,
    Func<CatalogServiceHost?> resolveCatalogService,
    IBackgroundTaskService backgroundTasks)
{
    public Task<IAsyncDisposable> AttachAsync(string folderId, int generation, CancellationToken cancellationToken) =>
        backgroundTasks.AttachAsync(new InternetSourceRefreshTask(this, folderId, generation), cancellationToken);

    private sealed class InternetSourceRefreshTask(InternetSourceBackgroundTaskSourceFactory factory, string folderId,
        int generation) : IBackgroundTask
    {
        public int RescheduleInterval => 15;

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            if (!NetworkAvailability.Current.IsOnline)
            {
                return;
            }

            var connectionLost = NetworkAvailability.Current.ConnectionLost;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, connectionLost);
            try
            {
                await Dispatcher.UIThread.InvokeAsync<Task>(() =>
                {
                    if (linked.IsCancellationRequested ||
                        factory.activeCatalog() is not { IsCatalogLoading: false, HasLockedCatalogProperties: false } ||
                        factory.resolveCatalogService() is not { } catalogService)
                    {
                        return Task.CompletedTask;
                    }

                    return catalogService.RefreshDueSourceAsync(App.GetLiveSources(factory.pluginManager), folderId,
                        generation, DateTimeOffset.UtcNow, linked.Token);
                }, DispatcherPriority.Background, linked.Token).GetTask().Unwrap().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
            }
        }
    }

    private readonly Func<MainWindowViewModel?> activeCatalog = activeCatalog;
    private readonly PluginManager pluginManager = pluginManager;
    private readonly Func<CatalogServiceHost?> resolveCatalogService = resolveCatalogService;
}

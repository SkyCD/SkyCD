using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Services;

namespace SkyCD.Core.BackgroundServices;

public sealed class PluginBackgroundTaskService(AppBackgroundServiceHost host, ILogger<PluginBackgroundTaskService> logger)
    : IBackgroundTaskService
{
    public async Task<IAsyncDisposable> AttachAsync(IBackgroundTask task, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task is IPluginCapability)
        {
            throw new ArgumentException("A background task must be separate from plugin capabilities.", nameof(task));
        }

        var worker = new ScheduledPluginTask(task.GetType().Assembly.GetName().Name ?? task.GetType().Name, task, logger);
        if (!await host.AttachAsync(worker, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The background task host is shutting down.");
        }

        return new Registration(host, worker);
    }

    private sealed class Registration(AppBackgroundServiceHost host, ScheduledPluginTask worker) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(host.DetachAsync(worker));
    }
}

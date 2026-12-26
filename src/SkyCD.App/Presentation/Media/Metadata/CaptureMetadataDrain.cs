using System;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Coalesces capture notifications without losing a request during worker shutdown.</summary>
internal sealed class CaptureMetadataDrain
{
    private readonly object gate = new();
    private Worker? active;

    internal Task Request(Func<CancellationToken, Task> drain)
    {
        lock (gate)
        {
            if (active is { } running)
            {
                running.Requested = true;
                return running.Task;
            }

            var worker = new Worker();
            active = worker;
            worker.Task = Task.Run(() => RunAsync(worker, drain));
            return worker.Task;
        }
    }

    internal void Stop()
    {
        lock (gate)
        {
            var running = active;
            active = null;
            running?.Lifetime.Cancel();
        }
    }

    private async Task RunAsync(Worker worker, Func<CancellationToken, Task> drain)
    {
        using var lifetime = worker.Lifetime;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                await drain(lifetime.Token).ConfigureAwait(false);
                lock (gate)
                {
                    if (active != worker)
                        return;

                    if (!worker.Requested)
                    {
                        active = null;
                        return;
                    }

                    worker.Requested = false;
                }
            }
        }
        finally
        {
            lock (gate)
            {
                if (active == worker)
                    active = null;
            }
        }
    }

    private sealed class Worker
    {
        internal readonly CancellationTokenSource Lifetime = new();
        internal Task Task = Task.CompletedTask;
        internal bool Requested;
    }
}

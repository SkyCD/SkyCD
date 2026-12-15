using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Host.Media;

/// <summary>One host queue for metadata work, with priority ordering for pending jobs and bounded concurrency.</summary>
public sealed class MetadataWorkQueue
{
    private readonly object gate = new();
    private readonly PriorityQueue<IJob, (bool Background, long Priority, long Arrival)> pending = new();
    private readonly AsyncLocal<Execution?> current = new();
    private readonly int concurrency;
    private long arrival;
    private int workers;

    public MetadataWorkQueue(int concurrency = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(concurrency);
        this.concurrency = concurrency;
    }

    internal async Task<T> EnqueueAsync<T>(int priority, Func<CancellationToken, Task<T>> run,
        CancellationToken cancellationToken, bool background = false)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // A plugin can ask the host for metadata while it is already gathering. Keep that work in its
        // current slot so a gatherer awaiting a nested lookup cannot deadlock the queue.
        if (current.Value is { Active: true })
            return await run(cancellationToken).ConfigureAwait(false);

        var job = new Job<T>(run, cancellationToken);
        using var registration = cancellationToken.UnsafeRegister(
            static (state, _) => ((Job<T>)state!).CancelIfPending(), job);
        lock (gate)
        {
            pending.Enqueue(job, (background, -(long)priority, arrival++));
            if (workers < concurrency)
            {
                workers++;
                _ = Task.Run(DrainAsync);
            }
        }

        return await job.Completion.ConfigureAwait(false);
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            IJob job;
            lock (gate)
            {
                if (!pending.TryDequeue(out job!, out _))
                {
                    workers--;
                    return;
                }
            }

            var execution = new Execution();
            current.Value = execution;
            try
            {
                await job.RunAsync().ConfigureAwait(false);
            }
            finally
            {
                execution.Active = false;
                current.Value = null;
            }
        }
    }

    private sealed class Execution
    {
        internal volatile bool Active = true;
    }

    private interface IJob
    {
        Task RunAsync();
    }

    private sealed class Job<T>(Func<CancellationToken, Task<T>> run, CancellationToken cancellationToken) : IJob
    {
        private readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int claimed;

        internal Task<T> Completion => completion.Task;

        internal void CancelIfPending()
        {
            if (Interlocked.Exchange(ref claimed, 1) == 0)
                completion.TrySetCanceled(cancellationToken);
        }

        public async Task RunAsync()
        {
            if (Interlocked.Exchange(ref claimed, 1) != 0) return;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(await run(cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException exception)
            {
                completion.TrySetCanceled(exception.CancellationToken);
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }
    }
}

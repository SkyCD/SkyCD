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
    private readonly Dictionary<object, HashSet<Task>> unfinished = new(ReferenceEqualityComparer.Instance);
    private readonly int concurrency;
    private long arrival;
    private int workers;

    public MetadataWorkQueue(int concurrency = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(concurrency);
        this.concurrency = concurrency;
    }

    internal bool IsNested => current.Value is { Active: true };

    internal async Task<T> EnqueueAsync<T>(int priority, Func<CancellationToken, Task<T>> run,
        CancellationToken cancellationToken, bool background = false, bool inlineNested = true)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // A plugin can ask the host for metadata while it is already gathering. Keep that work in its
        // current slot so a gatherer awaiting a nested lookup cannot deadlock the queue.
        if (inlineNested && IsNested)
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

    internal bool HasUnfinishedCall(object provider)
    {
        lock (gate)
        {
            if (!unfinished.TryGetValue(provider, out var calls))
                return false;

            calls.RemoveWhere(static task => task.IsCompleted);
            return calls.Count > 0;
        }
    }

    // The caller can report a timeout promptly while the worker still accounts for the running callback.
    internal void TrackUnfinishedCall(object provider, Task operation)
    {
        lock (gate)
        {
            if (!operation.IsCompleted)
            {
                if (!unfinished.TryGetValue(provider, out var calls))
                    unfinished.Add(provider, calls = []);
                calls.Add(operation);
                current.Value?.Hold(operation);
            }
        }

        _ = operation.ContinueWith(completed =>
        {
            _ = completed.Exception;
            lock (gate)
            {
                if (!unfinished.TryGetValue(provider, out var calls))
                    return;

                calls.Remove(completed);
                if (calls.Count == 0)
                    unfinished.Remove(provider);
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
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
                await execution.FinishAsync().ConfigureAwait(false);
                current.Value = null;
            }
        }
    }

    private sealed class Execution
    {
        private readonly object gate = new();
        private List<Task> held = [];
        internal volatile bool Active = true;

        internal void Hold(Task operation)
        {
            lock (gate)
            {
                if (Active)
                    held.Add(operation);
            }
        }

        internal async Task FinishAsync()
        {
            while (true)
            {
                List<Task> pending;
                lock (gate)
                {
                    if (held.Count == 0)
                    {
                        Active = false;
                        return;
                    }

                    pending = held;
                    held = [];
                }

                try
                {
                    await Task.WhenAll(pending).ConfigureAwait(false);
                }
                catch
                {
                    // The lookup already reported the timeout or cancellation. Observe late faults.
                }
            }
        }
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

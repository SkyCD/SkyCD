using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Plugin.Host.Media;

internal sealed record MetadataStage(int Priority,
    Func<PropertiesCollectionSnapshot, CancellationToken, Task> RunAsync);

/// <summary>Runs metadata gatherers in priority order against the collected properties for one item.</summary>
internal sealed class MetadataPipeline(MetadataWorkQueue queue, IDictionary<string, object?> initial)
{
    private readonly PropertiesCollectionSnapshot properties = new(initial);

    internal void Commit() => properties.Commit();

    internal static PropertiesCollection CreateCollection(IEnumerable<KeyValuePair<string, object>>? initial)
    {
        var properties = new PropertiesCollection();
        foreach (var (key, value) in initial ?? [])
            properties[key] = value;

        return properties;
    }

    internal Task RunAsync(IEnumerable<MetadataStage> stages, CancellationToken cancellationToken,
        bool background = false)
    {
        var ordered = stages.OrderByDescending(stage => stage.Priority).ToArray();
        if (ordered.Length == 0)
            return Task.CompletedTask;

        if (queue.IsNested)
            return RunNestedAsync(ordered, cancellationToken, background);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Schedule(0);
        return completion.Task;

        void Schedule(int index)
        {
            Task<bool> job;
            try
            {
                job = queue.EnqueueAsync(ordered[index].Priority, async token =>
                {
                    await RunStageAsync(ordered[index], token).ConfigureAwait(false);
                    if (index + 1 < ordered.Length)
                        Schedule(index + 1);
                    else
                        completion.TrySetResult();
                    return true;
                }, cancellationToken, background, inlineNested: false);
            }
            catch (OperationCanceledException exception)
            {
                completion.TrySetCanceled(exception.CancellationToken);
                return;
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
                return;
            }

            _ = ForwardAsync(job);
        }

        async Task ForwardAsync(Task<bool> job)
        {
            try
            {
                await job.ConfigureAwait(false);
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

        async Task RunNestedAsync(MetadataStage[] stages, CancellationToken token, bool runInBackground)
        {
            foreach (var stage in stages)
            {
                await queue.EnqueueAsync(stage.Priority, async stageToken =>
                {
                    await RunStageAsync(stage, stageToken).ConfigureAwait(false);
                    return true;
                }, token, runInBackground).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
        }

        async Task RunStageAsync(MetadataStage stage, CancellationToken token)
        {
            using var provider = new PropertiesCollectionSnapshot(properties);
            await stage.RunAsync(provider, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            provider.Commit();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Host.Media;

internal sealed record MetadataStage(int Priority,
    Func<Dictionary<string, object>, CancellationToken, Task<Action<MetadataProperties>?>> RunAsync);

/// <summary>Executes metadata gatherers in priority order with an isolated, editable input per gatherer.</summary>
internal sealed class MetadataPipeline(MetadataWorkQueue queue, IEnumerable<KeyValuePair<string, object>>? initial)
{
    private readonly MetadataProperties properties = new(initial);

    internal IReadOnlyDictionary<string, object> CollectedProperties => properties.Snapshot();

    internal void SetProperty(string key, object value) => properties.Set(key, value);

    internal async Task RunAsync(IEnumerable<MetadataStage> stages, CancellationToken cancellationToken)
    {
        foreach (var stage in stages.OrderByDescending(stage => stage.Priority))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var editable = properties.Snapshot();
            var publish = await queue.EnqueueAsync(stage.Priority, token => stage.RunAsync(editable, token), cancellationToken)
                .ConfigureAwait(false);
            if (publish is null) continue;
            cancellationToken.ThrowIfCancellationRequested();
            properties.AcceptEdits(editable);
            publish(properties);
        }
    }
}

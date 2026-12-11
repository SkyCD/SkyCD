using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Host.Media;

internal sealed record MetadataStage(int Priority,
    Func<IDictionary<string, object>, CancellationToken, Task> RunAsync);

/// <summary>Runs metadata gatherers in priority order against the collected properties for one item.</summary>
internal sealed class MetadataPipeline(MetadataWorkQueue queue, IEnumerable<KeyValuePair<string, object>>? initial)
{
    private readonly Dictionary<string, object> properties = new(initial ?? [], StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, object> CollectedProperties => properties;

    internal void SetProperty(string key, object? value)
    {
        lock (properties)
        {
            if (value is null) properties.Remove(key);
            else properties[key] = value;
        }
    }

    internal async Task RunAsync(IEnumerable<MetadataStage> stages, CancellationToken cancellationToken)
    {
        foreach (var stage in stages.OrderByDescending(stage => stage.Priority))
        {
            await queue.EnqueueAsync(stage.Priority, async token =>
            {
                await stage.RunAsync(properties, token).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}

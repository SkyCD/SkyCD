using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Properties;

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

    internal async Task RunAsync(IEnumerable<MetadataStage> stages, CancellationToken cancellationToken,
        bool background = false)
    {
        foreach (var stage in stages.OrderByDescending(stage => stage.Priority))
        {
            await queue.EnqueueAsync(stage.Priority, async token =>
            {
                using var provider = new PropertiesCollectionSnapshot(properties);
                await stage.RunAsync(provider, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                provider.Commit();
                return true;
            }, cancellationToken, background).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}

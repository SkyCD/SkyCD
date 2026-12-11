using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Plugin.Host.Media;

internal sealed record MetadataStage(int Priority,
    Func<PropertiesCollectionSnapshot, CancellationToken, Task> RunAsync);

/// <summary>Runs metadata gatherers in priority order against the collected properties for one item.</summary>
internal sealed class MetadataPipeline(MetadataWorkQueue queue, IDictionary<string, object?> initial)
{
    private readonly PropertiesCollectionSnapshot properties = new(initial);

    internal void Commit() => properties.Commit();

    internal void SetProperty(string key, object? value)
    {
        if (value is null) properties.Remove(key);
        else properties[key] = value;
    }

    internal static PropertiesCollection CreateCollection(IEnumerable<KeyValuePair<string, object>>? initial)
    {
        var properties = new PropertiesCollection();
        foreach (var (key, value) in initial ?? [])
            properties[key] = value;

        return properties;
    }

    internal async Task RunAsync(IEnumerable<MetadataStage> stages, CancellationToken cancellationToken)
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
            }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}

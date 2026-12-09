using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataGathererInput
{
    internal static Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken,
        MetadataGatheringInput input, params (string Key, object? Value)[] context) =>
        GatherAsync(gatherer, target, properties, cancellationToken, input,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), context);

    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken,
        MetadataGatheringInput input, ISet<string> published,
        params (string Key, object? Value)[] context)
    {
        var defaults = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in context)
            if (value is not null && properties.TryAdd(key, value)) defaults.Add(key, value);

        try
        {
            if (!gatherer.IsSupported(target, input, properties)) return null;

            var result = await gatherer.GatherAsync(target, new GatheringProperties(properties, published), input, cancellationToken).ConfigureAwait(false);
            return result.Skipped ? null : result;
        }
        finally
        {
            foreach (var (key, value) in defaults)
                if (!published.Contains(key) && properties.TryGetValue(key, out var current) && Equals(current, value))
                    properties.Remove(key);
        }
    }
}

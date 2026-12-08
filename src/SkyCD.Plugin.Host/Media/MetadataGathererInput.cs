using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataGathererInput
{
    internal static async Task<MetadataGatheringResult> GatherAsync(IMetadataGatherer gatherer, MetadataTarget target,
        IDictionary<string, string> properties, CancellationToken cancellationToken,
        params (string Key, string? Value)[] context)
    {
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in context)
            if (value is not null && properties.TryAdd(key, value)) defaults.Add(key, value);

        try
        {
            return await gatherer.GatherAsync(target, properties, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var (key, value) in defaults)
                if (properties.TryGetValue(key, out var current) && current == value) properties.Remove(key);
        }
    }
}

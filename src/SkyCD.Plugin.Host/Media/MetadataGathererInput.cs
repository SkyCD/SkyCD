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
            if (value is not null) defaults.TryAdd(key, value);

        using var editable = new GatheringProperties(properties, published, defaults, cancellationToken);
        if (!gatherer.IsSupported(target, input, editable)) return null;

        var result = await gatherer.GatherAsync(target, editable, input, cancellationToken).ConfigureAwait(false);
        return result.Skipped ? null : result;
    }
}

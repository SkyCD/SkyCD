using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataGathererInput
{
    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MetadataTarget target,
        PropertiesCollectionSnapshot snapshot, CancellationToken cancellationToken,
        MetadataGatheringInput input, params (string Key, object? Value)[] context)
    {
        snapshot.SetContext(cancellationToken, context);
        using var editable = snapshot;
        var properties = editable.GathererProperties;
        if (!gatherer.IsSupported(target, input, properties)) return null;

        var result = await gatherer.GatherAsync(target, properties, input, cancellationToken).ConfigureAwait(false);
        return result.Skipped ? null : result;
    }
}

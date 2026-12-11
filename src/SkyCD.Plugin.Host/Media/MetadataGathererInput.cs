using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataGathererInput
{
    internal static string? Prepare(PropertiesCollectionSnapshot snapshot,
        CancellationToken token, params (string Key, object? Value)[] context)
    {
        snapshot.SetContext(token, context);
        return snapshot.TryGetValue(KnownPropertyKeys.MimeType, out var contentType) ? contentType as string : null;
    }

    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MetadataTarget target,
        PropertiesCollectionSnapshot snapshot, CancellationToken cancellationToken,
        MetadataGatheringInput input)
    {
        using var editable = snapshot;
        var properties = editable.GathererProperties;
        if (!gatherer.IsSupported(input)) return null;

        var result = await gatherer.GatherAsync(target, properties, input, cancellationToken).ConfigureAwait(false);
        return result.Skipped ? null : result;
    }
}

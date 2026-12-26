using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataGathererInput
{
    internal static string? Prepare(PropertiesCollectionSnapshot snapshot,
        CancellationToken token, params (string Key, object? Value)[] context)
    {
        snapshot.SetContext(token, context);
        return snapshot.TryGetValue(KnownPropertyKeys.MimeType, out var contentType) ? contentType as string : null;
    }

    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGathererCapability gatherer,
        PropertiesCollectionSnapshot snapshot, CancellationToken cancellationToken,
        MetadataGatheringInput input)
    {
        var properties = snapshot.GathererProperties;
        if (!gatherer.IsSupported(input)) return null;

        var result = await gatherer.GatherAsync(input, properties, cancellationToken).ConfigureAwait(false);
        return result.Skipped ? null : result;
    }
}

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Indexing;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataTargetAdapter
{
    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MediaTarget target,
        PropertiesCollectionSnapshot snapshot, IIndexWorkItemQueue? queue, CancellationToken cancellationToken)
    {
        var metadataTarget = ToTarget(target);
        using var input = new MetadataGatheringInput
        {
            MediaRoot = target,
            IndexQueue = queue,
            Path = metadataTarget.Kind is MetadataTargetKind.FilePath or MetadataTargetKind.Url ? metadataTarget.Value : null,
            MimeType = MetadataGathererInput.Prepare(snapshot, cancellationToken,
                ("MediaKind", target.Kind.ToString()), ("Name", target.Name))
        };
        return await MetadataGathererInput.GatherAsync(gatherer, metadataTarget, snapshot, cancellationToken, input)
            .ConfigureAwait(false);
    }

    private static MetadataTarget ToTarget(MediaTarget target)
    {
        if (target.Location is { Length: > 0 } location)
        {
            if (Path.IsPathFullyQualified(location)) return MetadataTarget.FilePath(location);
            if (Uri.TryCreate(location, UriKind.Absolute, out var url))
                return url.IsFile ? MetadataTarget.FilePath(url.LocalPath) : MetadataTarget.Url(location);
        }

        return MetadataTarget.Text(target.Name ?? string.Empty);
    }
}

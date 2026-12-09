using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataTargetAdapter
{
    internal static async Task<MetadataGatheringResult?> GatherAsync(IMetadataGatherer gatherer, MediaTarget target,
        IDictionary<string, object> properties, ISet<string> published, CancellationToken cancellationToken)
    {
        using var input = new MetadataGatheringInput { MediaRoot = target };
        return await MetadataGathererInput.GatherAsync(gatherer, ToTarget(target), properties, cancellationToken,
            input, published, ("MediaKind", target.Kind.ToString()), ("Name", target.Name)).ConfigureAwait(false);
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

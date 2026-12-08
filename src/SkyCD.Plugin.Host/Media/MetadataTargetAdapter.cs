using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataTargetAdapter(IMetadataGatherer gatherer) : IMediaTargetMetadataCapability
{
    public MediaTargetDescriptor Descriptor => gatherer.TargetDescriptor ?? new();

    public bool Supports(MediaTarget target) => true;

    internal Task<MetadataGatheringResult?> GatherAsync(MediaTarget target, IDictionary<string, string> properties,
        CancellationToken cancellationToken, IProgress<MediaProgress>? progress = null) =>
        MetadataGathererInput.GatherAsync(gatherer, ToTarget(target), properties, cancellationToken,
            new MetadataGatheringInput { MediaRoot = target, Progress = progress },
            ("MediaKind", target.Kind.ToString()), ("Name", target.Name));

    public async Task<MediaTargetCapture?> CaptureAsync(MediaTarget target, IProgress<MediaProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = await GatherAsync(target, new Dictionary<string, string>(), cancellationToken, progress).ConfigureAwait(false);
        return result is { Succeeded: true } ? result.TargetCapture : null;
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

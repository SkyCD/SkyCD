using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataTargetAdapter(IMetadataGatherer gatherer) : IMediaTargetMetadataCapability
{
    public MediaTargetDescriptor Descriptor => gatherer.TargetDescriptor ?? new();

    public bool Supports(MediaTarget target) => gatherer.SupportsTarget(target);

    internal Task<MetadataGatheringResult> GatherAsync(MetadataRequest request, CancellationToken cancellationToken) =>
        gatherer.GatherAsync(request, cancellationToken);

    public async Task<MediaTargetCapture?> CaptureAsync(MediaTarget target, System.IProgress<MediaProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = await GatherAsync(new MetadataRequest(null, null, "en") { Target = target, Progress = progress },
            cancellationToken).ConfigureAwait(false);
        return result.Succeeded ? result.TargetCapture : null;
    }
}

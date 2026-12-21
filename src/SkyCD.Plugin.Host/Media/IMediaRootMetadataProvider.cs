using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Host.Indexing;

namespace SkyCD.Plugin.Host.Media;

/// <summary>A capture tagged with the provider that produced it, so the host can key cached results.</summary>
public sealed record MediaRootProviderCapture(
    string PluginId,
    string PluginVersion,
    string Capability,
    MediaRootOutput Capture)
{
    public IReadOnlyList<IndexedWorkItem> IndexedItems { get; init; } = [];

    public IReadOnlyDictionary<string, object> Properties { get; init; } = new Dictionary<string, object>();
}

/// <summary>The gatherer's cache identity for a media root.</summary>
public sealed record MediaRootOutput(string SchemaId, int SchemaVersion = 1);

/// <summary>
/// Host seam used by the scanning and media collection flows. Implemented over the enabled plugin
/// capabilities and faked in portable tests; providers must never break a scan when a capture fails.
/// Captures are returned in provider priority order.
/// </summary>
public interface IMediaRootMetadataProvider
{
    /// <summary>Gets whether any media target provider is registered and enabled.</summary>
    bool HasProviders { get; }

    /// <summary>Captures immediate root properties without requesting indexed children.</summary>
    Task<IReadOnlyList<MediaRootProviderCapture>> CapturePropertiesAsync(MetadataGatheringInput target,
        IReadOnlyDictionary<string, object?> properties, CancellationToken cancellationToken) => CaptureAsync(target, properties, cancellationToken);

    /// <summary>Captures the medium through every supporting provider; empty when none identifies it.</summary>
    Task<IReadOnlyList<MediaRootProviderCapture>> CaptureAsync(MetadataGatheringInput target,
        IReadOnlyDictionary<string, object?> properties, CancellationToken cancellationToken);
}

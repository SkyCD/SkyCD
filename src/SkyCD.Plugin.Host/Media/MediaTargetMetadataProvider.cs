using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;

namespace SkyCD.Plugin.Host.Media;

/// <summary>A capture tagged with the provider that produced it, so the host can key cached results.</summary>
public sealed record MediaTargetProviderCapture(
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
public interface IMediaTargetMetadataProvider
{
    /// <summary>Gets whether any media target provider is registered and enabled.</summary>
    bool HasProviders { get; }

    /// <summary>Captures immediate root properties without requesting indexed children.</summary>
    Task<IReadOnlyList<MediaTargetProviderCapture>> CapturePropertiesAsync(MediaTarget target,
        CancellationToken cancellationToken) => CaptureAsync(target, cancellationToken);

    /// <summary>Captures the medium through every supporting provider; empty when none identifies it.</summary>
    Task<IReadOnlyList<MediaTargetProviderCapture>> CaptureAsync(MediaTarget target,
        CancellationToken cancellationToken);
}

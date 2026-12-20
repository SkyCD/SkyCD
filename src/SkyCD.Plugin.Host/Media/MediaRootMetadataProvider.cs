using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.Host.Media;

public sealed class MediaRootMetadataProvider : IMediaRootMetadataProvider
{
    private readonly MediaExtensionManager media;
    private readonly IndexWorkItemSequence workItems;

    public MediaRootMetadataProvider(MediaExtensionManager media, IndexWorkItemSequence workItems)
    {
        this.media = media;
        this.workItems = workItems;
    }

    public MediaRootMetadataProvider(IEnumerable<MediaProvider> providers, MetadataWorkQueue? metadataQueue = null)
    {
        media = new MediaExtensionManager(providers, metadataQueue: metadataQueue);
        workItems = new IndexWorkItemSequence(media, []);
    }

    public bool HasProviders => media.HasMetadataProviders;

    public Task<IReadOnlyList<MediaRootProviderCapture>> CapturePropertiesAsync(MetadataGatheringInput input,
        IReadOnlyDictionary<string, object?> properties, CancellationToken cancellationToken) =>
        CaptureAsync(input, properties, false, cancellationToken);

    public Task<IReadOnlyList<MediaRootProviderCapture>> CaptureAsync(MetadataGatheringInput input,
        IReadOnlyDictionary<string, object?> properties, CancellationToken cancellationToken) =>
        CaptureAsync(input, properties, true, cancellationToken);

    private async Task<IReadOnlyList<MediaRootProviderCapture>> CaptureAsync(MetadataGatheringInput input,
        IReadOnlyDictionary<string, object?> properties, bool includeIndexing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(properties);
        var target = ToTarget(input, properties);
        var collected = new Dictionary<string, object?>(properties, StringComparer.Ordinal);
        var results = await media.ProcessAsync(target, input, properties: collected, cancellationToken: cancellationToken,
            indexing: includeIndexing ? workItems : null).ConfigureAwait(false);
        return results.Where(result => !result.Failed).Select(result =>
            new MediaRootProviderCapture(result.PluginId, result.PluginVersion, result.Capability,
                new MediaRootOutput(result.SourceId!))
            {
                Properties = result.Properties ?? new Dictionary<string, object>(),
                IndexedItems = result.IndexedItems
            }).ToArray();
    }

    private static MetadataTarget ToTarget(MetadataGatheringInput input, IReadOnlyDictionary<string, object?> properties)
    {
        if (input.Path is { Length: > 0 } location)
        {
            if (Path.IsPathFullyQualified(location)) return MetadataTarget.FilePath(location);
            if (Uri.TryCreate(location, UriKind.Absolute, out var url))
                return url.IsFile ? MetadataTarget.FilePath(url.LocalPath) : MetadataTarget.Url(location);
        }
        return MetadataTarget.Text(properties.TryGetValue(KnownPropertyKeys.Name, out var name) ? name?.ToString() ?? string.Empty : string.Empty);
    }
}

using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Resolves a content-neutral or absent type from the registered extension table.</summary>
internal sealed class ExtensionMimeTypeGatherer(Func<string?, string?> resolve) : IMetadataGatherer
{
    public const int Priority = int.MaxValue - 1;

    public string SourceId => string.Empty;
    public string DisplayName => "Extension MIME type";
    public int GatheringPriority => Priority;

    public bool IsSupported(MetadataGatheringInput input) => !string.IsNullOrWhiteSpace(input.FileName);

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Success(SourceId));

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = properties.TryGetValue(KnownPropertyKeys.MimeType, out var value) ? value as string : null;
        if (string.IsNullOrWhiteSpace(current))
            current = input.MimeType;
        if (!MediaMimeType.IsGeneric(current))
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));

        if (input.FileExtension is not { Length: > 0 } extension)
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));

        var resolved = resolve("." + extension);
        if (string.IsNullOrWhiteSpace(resolved) || MediaMimeType.IsGeneric(resolved))
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));

        var normalized = MediaMimeType.Normalize(resolved) ?? resolved;
        if (!string.Equals(MediaMimeType.Normalize(current), normalized, StringComparison.OrdinalIgnoreCase))
            properties[KnownPropertyKeys.MimeType] = normalized;
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }
}

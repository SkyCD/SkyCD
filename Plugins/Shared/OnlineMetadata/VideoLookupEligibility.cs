using System;
using System.Net.Http.Headers;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Shared.OnlineMetadata;

internal static class VideoLookupEligibility
{
    internal static bool IsEligible(OnlineMetadataRequest request) =>
        MediaTypeHeaderValue.TryParse(request.File?.ContentType, out var contentType) &&
        contentType.MediaType is { } mediaType &&
        mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) &&
        !mediaType.AsSpan("video/".Length).Contains('*');

    internal static OnlineMetadataResult Ineligible(string sourceId) =>
        OnlineMetadataResult.Failure(sourceId, null, "the source requires a video file with a resolved MIME type");
}

using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaProviderResult(string PluginId, string PluginVersion, string Capability,
    MediaMetadataSchema? Schema, IReadOnlyDictionary<string, object>? Properties, MediaPreviewArtifact? Preview,
    bool Failed, bool TimedOut, string? FailureReason = null);

/// <summary>Per-provider execution budget.</summary>
public sealed record MediaExecutionLimits(long SourceBytes = 16 * 1024 * 1024,
    long ArtifactBytes = 4 * 1024 * 1024, int Concurrency = 2, int TimeoutMilliseconds = 5000);

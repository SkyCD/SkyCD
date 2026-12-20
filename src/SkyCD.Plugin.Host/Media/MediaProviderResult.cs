using System.Collections.Generic;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.SDK.Capabilities.Indexing;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaProviderResult(string PluginId, string PluginVersion, string Capability,
    IReadOnlyDictionary<string, object>? Properties, bool Failed, bool TimedOut, string? FailureReason = null)
{
    internal string? SourceId { get; init; }
    internal IndexWorkItemSet? PendingIndexItems { get; init; }
    internal IReadOnlyList<IndexedWorkItem> IndexedItems { get; init; } = [];
}

/// <summary>Per-provider execution budget.</summary>
public sealed record MediaExecutionLimits(long SourceBytes = 16 * 1024 * 1024,
    long ArtifactBytes = 4 * 1024 * 1024, int Concurrency = 2, int TimeoutMilliseconds = 5000);

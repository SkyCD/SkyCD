using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>The merged facts plus the completed gatherer results of one online lookup pass.</summary>
public sealed record CatalogOnlineMetadataRun(IReadOnlyDictionary<string, string> Facts,
    IReadOnlyList<MetadataGatheringResult> Results)
{
    /// <summary>The properties available after this pass, including successful gatherer edits.</summary>
    public IReadOnlyDictionary<string, string>? CollectedProperties { get; init; }
}

/// <summary>
/// Access to the enabled online metadata gatherers for host catalog workflows.
/// </summary>
public interface ICatalogOnlineMetadataService
{
    /// <summary>Source ids the host can serve right now, in a stable order.</summary>
    IReadOnlyList<string> SourceIds { get; }

    /// <summary>Known hosts of every available source, for recognizing a pasted source URL.</summary>
    IReadOnlyList<string> KnownHosts { get; }

    /// <summary>
    /// Runs the requested sources in order, merging facts so an earlier source wins a shared key, and isolates
    /// every source so a failure or timeout in one cannot stop the others.
    /// </summary>
    Task<CatalogOnlineMetadataRun> FetchAsync(IReadOnlyList<string> sourceIds, MetadataTarget target, string language,
        IReadOnlyDictionary<string, string> properties, TimeSpan timeout, CancellationToken cancellationToken,
        MetadataGatheringInput? file = null);
}

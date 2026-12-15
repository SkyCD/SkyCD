using System;
using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Media;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Host.Media;

/// <summary>
/// The outcome of one source lookup. A failure is captured as data rather than thrown so one broken site
/// never stops the others; the host keeps every result for diagnostics and provenance.
/// </summary>
public sealed record CatalogOnlineMetadataResult
{
    private static readonly IReadOnlyDictionary<string, string> NoFacts =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private CatalogOnlineMetadataResult(string sourceId, string? sourceUrl, bool succeeded,
        IReadOnlyDictionary<string, string> facts, string? error)
    {
        if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("Source id is required.", nameof(sourceId));
        SourceId = sourceId;
        SourceUrl = string.IsNullOrWhiteSpace(sourceUrl) ? null : sourceUrl;
        Succeeded = succeeded;
        Facts = facts;
        Error = error;
    }

    /// <summary>Stable source identifier (for example <c>wikipedia</c>).</summary>
    public string SourceId { get; }

    /// <summary>The document URL the source fetched, or null when it never reached the network.</summary>
    public string? SourceUrl { get; }

    /// <summary>True when the source returned at least one usable fact.</summary>
    public bool Succeeded { get; }

    /// <summary>Named facts the source produced; empty when it failed or found nothing.</summary>
    public IReadOnlyDictionary<string, string> Facts { get; }

    /// <summary>Sanitized failure reason, or null on success.</summary>
    public string? Error { get; }

    /// <summary>Records a source that resolved a document and returned facts.</summary>
    public static CatalogOnlineMetadataResult Success(string sourceId, string? sourceUrl,
        IReadOnlyDictionary<string, string> facts) =>
        new(sourceId, sourceUrl, true,
            facts ?? throw new ArgumentNullException(nameof(facts)), null);

    /// <summary>Records a source that could not produce facts, with a sanitized reason when one is known.</summary>
    public static CatalogOnlineMetadataResult Failure(string sourceId, string? sourceUrl, string? error) =>
        new(sourceId, sourceUrl, false, NoFacts, Sanitize(error));

    private static string? Sanitize(string? reason)
    {
        var trimmed = (reason ?? string.Empty).Trim();
        return trimmed.Length == 0 ? null : trimmed.Length > 500 ? trimmed[..500] : trimmed;
    }
}

/// <summary>The merged facts plus the per-source outcomes of one online lookup pass.</summary>
public sealed record CatalogOnlineMetadataRun(IReadOnlyDictionary<string, string> Facts,
    IReadOnlyList<CatalogOnlineMetadataResult> Results)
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

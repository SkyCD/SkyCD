using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Plugin.Filter.AiContent.Contracts;

/// <summary>
/// Content-based exclusion evaluated while files are added or scanned. A capability is
/// consulted only while <see cref="IsConfigured"/> is true; every failure must fail open
/// (return an included result) so files are never lost to a filter error.
/// </summary>
public interface IAiContentFilterCapability : IPluginCapability
{
    /// <summary>True while the prompt selects an AI target, so the host knows the filter is active.</summary>
    bool IsConfigured { get; }

    Task<AiContentFilterResult> ShouldExcludeAsync(
        AiContentFilterQuery query,
        CancellationToken cancellationToken = default);
}

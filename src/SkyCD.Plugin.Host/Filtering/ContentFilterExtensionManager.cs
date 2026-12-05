using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Filter.AiContent.Contracts;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Host.Filtering;

/// <summary>
/// Host facade for content-based exclusion contributed by enabled filter plugins. A file is
/// excluded when any configured filter returns an exclusion verdict; every failure fails open
/// so files are never lost to a filter error. It is domain-neutral: no specific filter is referenced.
/// </summary>
public sealed class ContentFilterExtensionManager
{
    private readonly IReadOnlyList<IAiContentFilterCapability> capabilities;

    public ContentFilterExtensionManager(IEnumerable<IAiContentFilterCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        this.capabilities = capabilities.ToArray();
    }

    public IReadOnlyList<IAiContentFilterCapability> Capabilities => capabilities;

    /// <summary>True while at least one enabled filter has an active prompt to evaluate.</summary>
    public bool HasConfiguredFilters => capabilities.Any(SafeIsConfigured);

    /// <summary>
    /// Asks every configured filter about one file. Returns the first exclusion verdict,
    /// or an included result when no filter excludes the file.
    /// </summary>
    public async Task<AiContentFilterResult> ShouldExcludeAsync(
        AiContentFilterQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var capability in capabilities)
        {
            if (!SafeIsConfigured(capability))
            {
                continue;
            }

            AiContentFilterResult verdict;
            try
            {
                verdict = await capability.ShouldExcludeAsync(query, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "filter", exception);
                continue;
            }

            if (verdict is not null && verdict.IsExcluded)
            {
                return verdict;
            }
        }

        return AiContentFilterResult.Included();
    }

    private static bool SafeIsConfigured(IAiContentFilterCapability capability)
    {
        try
        {
            return capability.IsConfigured;
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(capability.GetType(), "filter", exception);
            return false;
        }
    }
}

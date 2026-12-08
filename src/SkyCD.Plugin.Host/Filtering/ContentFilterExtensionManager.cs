using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.ContentFiltering;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Host.Filtering;

/// <summary>
/// Host facade for content-based exclusion contributed by enabled filter plugins. A file is
/// excluded when any configured filter returns an exclusion verdict; every failure fails open
/// so files are never lost to a filter error. It is domain-neutral: no specific filter is referenced.
/// </summary>
public sealed class ContentFilterExtensionManager
{
    private readonly IReadOnlyList<IContentFilterCapability> capabilities;

    public ContentFilterExtensionManager(IEnumerable<IContentFilterCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        this.capabilities = capabilities.ToArray();
    }

    public IReadOnlyList<IContentFilterCapability> Capabilities => capabilities;

    /// <summary>True while at least one enabled filter is ready to evaluate files.</summary>
    public bool HasConfiguredFilters => capabilities.Any(SafeIsConfigured);

    /// <summary>
    /// Returns true as soon as a configured filter excludes the file.
    /// </summary>
    public async Task<bool> ShouldExcludeAsync(
        ContentFilterQuery query,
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

            try
            {
                if (await capability.ShouldExcludeAsync(query, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "filter", exception);
            }
        }

        return false;
    }

    private static bool SafeIsConfigured(IContentFilterCapability capability)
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

using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Reads the provider ids that capabilities request through <see cref="IRequiredPluginConsumer"/>. The
/// host knows only the SDK hook and the provider id the contract names; the NuGet reference between the
/// packages is what decides the provider.
/// </summary>
public static class RequiredPluginConsumers
{
    /// <summary>Provider plugin ids the given capability instances request, in ordinal order.</summary>
    public static IReadOnlyList<string> GetProviderIds(IEnumerable<IPluginCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capabilities
            .OfType<IRequiredPluginConsumer>()
            .Select(static consumer => consumer.ProviderId)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

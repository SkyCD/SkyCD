using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Connects capabilities that consume another plugin's capability through
/// <see cref="IRequiredPluginCapabilityConsumer"/>. The host knows only the SDK hook and the provider id
/// the contract names; the NuGet reference between the packages is what decides the provider.
/// </summary>
public static class RequiredPluginCapabilities
{
    /// <summary>Provider plugin ids the given capability instances request, in ordinal order.</summary>
    public static IReadOnlyList<string> GetProviderIds(IEnumerable<IPluginCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        return capabilities
            .OfType<IRequiredPluginCapabilityConsumer>()
            .Select(static consumer => consumer.ProviderId)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Wraps the given plugin's capabilities in the provider view a consumer receives.</summary>
    public static IPluginCapabilityProvider CreateProviderView(DiscoveredPlugin provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return new PluginCapabilityProvider(provider);
    }

    private sealed class PluginCapabilityProvider(DiscoveredPlugin plugin) : IPluginCapabilityProvider
    {
        public TCapability? GetCapability<TCapability>()
            where TCapability : class, IPluginCapability =>
            plugin.Capabilities.OfType<TCapability>().FirstOrDefault();
    }
}

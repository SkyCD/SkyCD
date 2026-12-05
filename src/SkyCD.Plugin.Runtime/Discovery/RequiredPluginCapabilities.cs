using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Resolves the capabilities a plugin requests through
/// <see cref="IRequiredPluginCapabilityConsumer{TCapability}"/> from the enabled plugin set. The host
/// sees only the SDK hook and the requested contract type, never the provider-owned interface.
/// </summary>
public static class RequiredPluginCapabilities
{
    /// <summary>
    /// Returns the distinct capability contracts requested by the given capability instances.
    /// </summary>
    public static IReadOnlyList<Type> GetRequirementTypes(IEnumerable<IPluginCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        var types = new HashSet<Type>();
        foreach (var capability in capabilities)
        {
            foreach (var interfaceType in capability.GetType().GetInterfaces())
            {
                if (interfaceType.IsGenericType &&
                    interfaceType.GetGenericTypeDefinition() == typeof(IRequiredPluginCapabilityConsumer<>))
                {
                    types.Add(interfaceType.GetGenericArguments()[0]);
                }
            }
        }

        return types.OrderBy(static type => type.FullName ?? type.Name, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Picks the provider capability for one requirement. Plugins named by
    /// <see cref="DiscoveredPlugin.RequiredPluginIds"/> win when they publish the contract; otherwise the
    /// highest plugin version wins, then the ordinal plugin id. The consumer itself never provides.
    /// </summary>
    public static IPluginCapability? SelectProvider(DiscoveredPlugin consumer, Type capabilityType,
        IEnumerable<DiscoveredPlugin> enabledPlugins)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(capabilityType);
        ArgumentNullException.ThrowIfNull(enabledPlugins);

        var candidates = enabledPlugins
            .Where(plugin => !string.Equals(plugin.Id, consumer.Id, StringComparison.OrdinalIgnoreCase))
            .Select(plugin => (Plugin: plugin, Capability: FindCapability(plugin, capabilityType)))
            .Where(candidate => candidate.Capability is not null)
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        var requiredIds = consumer.RequiredPluginIds;
        if (requiredIds.Count > 0)
        {
            var preferred = candidates
                .Where(candidate => requiredIds.Contains(candidate.Plugin.Id, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            if (preferred.Length > 0)
            {
                candidates = preferred;
            }
        }

        return candidates
            .OrderByDescending(candidate => candidate.Plugin.Version)
            .ThenBy(candidate => candidate.Plugin.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(candidate => candidate.Plugin.Id, StringComparer.Ordinal)
            .Select(candidate => candidate.Capability!)
            .First();
    }

    /// <summary>Invokes the consumer hook for one requested contract type.</summary>
    public static void Initialize(IPluginCapability consumer, Type capabilityType, IPluginCapability? provider)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(capabilityType);

        var contract = typeof(IRequiredPluginCapabilityConsumer<>).MakeGenericType(capabilityType);
        if (!contract.IsInstanceOfType(consumer))
        {
            throw new ArgumentException(
                $"Capability {consumer.GetType().FullName} does not consume {capabilityType.FullName}.",
                nameof(consumer));
        }

        var method = contract.GetMethod(nameof(
            IRequiredPluginCapabilityConsumer<IPluginCapability>.InitializeRequiredCapability));
        method!.Invoke(consumer, [provider]);
    }

    private static IPluginCapability? FindCapability(DiscoveredPlugin plugin, Type capabilityType)
    {
        foreach (var capability in plugin.Capabilities)
        {
            if (capabilityType.IsInstanceOfType(capability))
            {
                return capability;
            }
        }

        return null;
    }
}

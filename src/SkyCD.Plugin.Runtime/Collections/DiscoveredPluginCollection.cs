using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.Collections;

public sealed class DiscoveredPluginCollection : List<DiscoveredPlugin>
{
    public void RegisterPluginServices(IRegistrator registrator)
    {
        ArgumentNullException.ThrowIfNull(registrator);

        foreach (var plugin in this)
        {
            plugin.RegisterPluginServices(registrator);
        }
    }

    public void Import(
        IReadOnlyCollection<DiscoveredPlugin> discovered,
        IReadOnlyList<PluginDocument> descriptors)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        ArgumentNullException.ThrowIfNull(descriptors);

        Clear();
        var descriptorsById = descriptors
            .Where(static descriptor => !string.IsNullOrWhiteSpace(descriptor.Id))
            .ToDictionary(static descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase);

        var enabled = discovered.Where(plugin =>
                !descriptorsById.TryGetValue(plugin.Id, out var descriptor) ||
                (descriptor.IsEnabled && descriptor.IsAvailable))
            .ToDictionary(plugin => plugin.Id, StringComparer.OrdinalIgnoreCase);
        var results = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in enabled.Values)
        {
            if (CanActivate(plugin.Id))
            {
                Add(plugin);
            }
        }

        bool CanActivate(string id)
        {
            if (results.TryGetValue(id, out var result))
            {
                return result;
            }

            if (!enabled.TryGetValue(id, out var candidate) || !visiting.Add(id))
            {
                return false;
            }

            result = candidate.RequiredPluginIds.All(CanActivate) &&
                     candidate.RequiredCapabilityTypes.All(capabilityType => HasProvider(candidate, capabilityType));
            visiting.Remove(id);
            results[id] = result;
            return result;
        }

        bool HasProvider(DiscoveredPlugin consumer, Type capabilityType) =>
            enabled.Values.Any(provider =>
                !string.Equals(provider.Id, consumer.Id, StringComparison.OrdinalIgnoreCase) &&
                provider.ProvidesCapability(capabilityType) &&
                CanActivate(provider.Id));
    }
}

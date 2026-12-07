using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Runtime.Discovery;

namespace SkyCD.Presentation.Localization;

/// <summary>Synchronizes discovered plugin catalogs while isolating provider failures.</summary>
public sealed class PluginTranslationRegistry(ILocalizationService localizer, ILogger<PluginTranslationRegistry> logger)
{
    private readonly HashSet<string> registered = new(StringComparer.Ordinal);

    public void Refresh(IEnumerable<DiscoveredPlugin> plugins)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plugin in plugins)
        {
            var providers = plugin.Capabilities.OfType<ILocalizationPluginCapability>().ToArray();
            if (providers.Length == 0)
            {
                continue;
            }

            // Domains follow plugin assembly names (plugins.metadata.opensubtitles), not the persisted
            // plugin IDs; anything outside the SkyCD.Plugin.* convention keeps its legacy ID-based domain.
            var namespaceName = TranslationNamespace.FromAssemblyName(
                providers[0].GetType().Assembly.GetName().Name, plugin.Id);
            active.Add(namespaceName);
            try
            {
                localizer.Register(namespaceName, new PluginTranslationProvider(providers));
                localizer.RegisterPluginNamespace(plugin.Id, namespaceName);
                registered.Add(namespaceName);
            }
            catch (Exception exception)
            {
                // Plugin code is an isolation boundary: keep the last good catalog on refresh.
                logger.LogWarning(exception, "Could not load translations for plugin '{PluginId}'.", plugin.Id);
            }
        }

        foreach (var removed in registered.Except(active).ToArray())
        {
            localizer.Unregister(removed);
            registered.Remove(removed);
        }
    }
}

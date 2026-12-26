using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.SDK.Localization.AutomaticTranslation;


namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginAutomaticTranslationServices(Func<DiscoveredPlugin[]> plugins,
    ILogger logger)
{
    public IReadOnlyList<ConfiguredAutomaticTranslator> Configured =>
        GetRoutes().Select(route => new ConfiguredAutomaticTranslator(route.Id,
            route.Method.Name, route.Provider.Name,
            route.Method.Icon is { Length: > 0 } icon ? icon : route.Provider.Icon)).ToArray();

    public Task<string> TranslateAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(langTo);

        var route = GetRoutes().FirstOrDefault(route => StringComparer.Ordinal.Equals(route.Id, serviceId))
            ?? throw new AutomaticTranslatorUnavailableException(serviceId);
        return route.Provider.TranslateAsync(route.Method.Id, text, langFrom, langTo,
            cancellationToken);
    }

    private IEnumerable<Route> GetRoutes()
    {
        foreach (var plugin in plugins())
        {
            foreach (var provider in plugin.Capabilities.OfType<IAutomaticTranslatorCapability>())
            {
                AutomaticTranslationMethod[] methods;
                try
                {
                    var configured = provider.ConfiguredMethodIds;
                    methods = provider.Methods.Where(method => configured.Contains(method.Id)).ToArray();
                }
                catch (Exception exception)
                {
                    logger.LogWarning("Could not enumerate automatic translators for {PluginId} ({ErrorType}).",
                        plugin.Id, exception.GetType().Name);
                    continue;
                }

                foreach (var method in methods)
                {
                    var id = $"{Uri.EscapeDataString(plugin.Id)}/{Uri.EscapeDataString(method.Id)}";
                    yield return new Route(id, method, provider);
                }
            }
        }
    }

    private sealed record Route(string Id, AutomaticTranslationMethod Method, IAutomaticTranslatorCapability Provider);
}

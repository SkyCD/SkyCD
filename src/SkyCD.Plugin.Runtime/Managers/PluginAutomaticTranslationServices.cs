using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginAutomaticTranslationServices(Func<DiscoveredPlugin[]> plugins,
    Func<string, IReadOnlyDictionary<string, string?>>? getSettings, IArtifactIntelligentService aiServices,
    ILogger logger)
{
    private const string AiServicePrefix = "ai:";
    private static readonly AutomaticTranslationMethod AiMethod = new("ai", "AI");

    public IReadOnlyList<ConfiguredAutomaticTranslator> Configured =>
        GetRoutes().Select(route => new ConfiguredAutomaticTranslator(route.Id,
            route.Method.Name, route.Provider.Name, route.Method, route.Provider.Icon))
            .Concat(aiServices.AvailableServices.Values.Where(service => service.IsThinking == true)
                .Select(service => new ConfiguredAutomaticTranslator(AiServicePrefix + service.Id, service.Name,
                    service.Name, AiMethod, service.Icon))).ToArray();

    public Task<string> TranslateAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(langTo);

        if (serviceId.StartsWith(AiServicePrefix, StringComparison.Ordinal))
        {
            return TranslateWithAiAsync(serviceId[AiServicePrefix.Length..], text, langFrom, langTo,
                cancellationToken);
        }

        var route = GetRoutes().FirstOrDefault(route => StringComparer.Ordinal.Equals(route.Id, serviceId))
            ?? throw new AutomaticTranslatorUnavailableException(serviceId);
        return route.Provider.TranslateAsync(route.Method.Id, route.Settings, text, langFrom, langTo,
            cancellationToken);
    }

    private async Task<string> TranslateWithAiAsync(string aiServiceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken)
    {
        if (!aiServices.AvailableServices.TryGetValue(aiServiceId, out var service) || service.IsThinking != true)
        {
            throw new AutomaticTranslatorUnavailableException(AiServicePrefix + aiServiceId);
        }

        var target = CultureInfo.GetCultureInfo(langTo).EnglishName;
        var source = langFrom is null ? "Detect the source language." :
            $"The source language is {CultureInfo.GetCultureInfo(langFrom).EnglishName}.";
        var instructions = $"Translate the supplied plain text to {target}. {source} Return only the translation.";
        var result = await aiServices.AskAsync(aiServiceId, text, instructions, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(result.Text) ? throw new AiEmptyResultException() : result.Text;
    }

    private IEnumerable<Route> GetRoutes()
    {
        if (getSettings is null)
        {
            yield break;
        }

        foreach (var plugin in plugins())
        {
            var providers = plugin.Capabilities.OfType<IAutomaticTranslatorCapability>().ToArray();
            if (providers.Length == 0)
            {
                continue;
            }

            var settings = getSettings(plugin.Id);
            foreach (var provider in providers)
            {
                AutomaticTranslationMethod[] methods;
                try
                {
                    var configured = provider.GetConfiguredMethodIds(settings);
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
                    yield return new Route(id, method, provider, settings);
                }
            }
        }
    }

    private sealed record Route(string Id, AutomaticTranslationMethod Method, IAutomaticTranslatorCapability Provider,
        IReadOnlyDictionary<string, string?> Settings);
}

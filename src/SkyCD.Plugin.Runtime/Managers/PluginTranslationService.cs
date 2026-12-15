using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginTranslationService(
    Func<(Func<string, string> Get, Func<string, object[], string> Format)?> resolveLookup,
    PluginAutomaticTranslationServices automaticTranslations) : ITranslationService
{
    public List<EmbeddedTranslationCatalog> Catalogs { get; } = [];

    public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators =>
        automaticTranslations.Configured;

    public string Get(string key) => resolveLookup()?.Get(key) ?? key;

    public string Format(string key, params object[] arguments) => resolveLookup()?.Format(key, arguments) ?? key;

    public void RegisterCatalog(EmbeddedTranslationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        Catalogs.Add(catalog);
    }

    public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken = default) =>
        automaticTranslations.TranslateAsync(serviceId, text, langFrom, langTo, cancellationToken);
}

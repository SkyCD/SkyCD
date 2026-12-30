using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using I18Next.Net;
using I18Next.Net.Plugins;
using SkyCD.UI.Localization;

namespace SkyCD.Cli;

internal sealed class CliCatalogTranslator(LocalizationService localization) : ITranslator
{
    private readonly II18Next i18n = localization.I18Next;

    internal static II18Next CreateI18Next(LocalizationService localization)
    {
        var i18n = localization.I18Next;
        return new I18NextNet(i18n.Backend, new CliCatalogTranslator(localization), i18n.LanguageDetector)
        {
            Language = i18n.Language,
        };
    }

    public List<IPostProcessor> PostProcessors => i18n.Translator.PostProcessors;

    public event EventHandler<MissingKeyEventArgs> MissingKey
    {
        add => i18n.Translator.MissingKey += value;
        remove => i18n.Translator.MissingKey -= value;
    }

    public Task<string> TranslateAsync(string language, string key, IDictionary<string, object> args,
        TranslationOptions options) =>
        i18n.Ta(language, GetCatalogKey(key), args);

    public Task<IDictionary<string, object>> TranslateObjectAsync(string language, string key,
        IDictionary<string, object> args, TranslationOptions options) =>
        i18n.TaObject(language, GetCatalogKey(key), args);

    public Task<bool> ExistsAsync(string language, string key, IDictionary<string, object> args,
        TranslationOptions options) =>
        i18n.ExistsAsync(language, GetCatalogKey(key), args);

    private string GetCatalogKey(string key) =>
        localization.GetI18NextKey(key) ?? $"core:message.cli_framework.{key.ToLowerInvariant()}";
}

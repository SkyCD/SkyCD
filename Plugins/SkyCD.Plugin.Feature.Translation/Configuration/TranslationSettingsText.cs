using System.Collections.Generic;
using SkyCD.Translation.Contracts;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

internal static class TranslationSettingsText
{
    private const string Prefix = "plugins." + ITranslator.ProviderId + ".ui.";

    public const string Title = Prefix + "Title";
    public const string Provider = Prefix + "Provider";
    public const string ApiKey = Prefix + "ApiKey";
    public const string Region = Prefix + "Region";
    public const string GoogleSetup = Prefix + "GoogleSetup";
    public const string DeepLFreeSetup = Prefix + "DeepLFreeSetup";
    public const string DeepLProSetup = Prefix + "DeepLProSetup";
    public const string AzureSetup = Prefix + "AzureSetup";
    public const string UnavailableAi = Prefix + "UnavailableAi";
    public const string UnavailableAiSetup = Prefix + "UnavailableAiSetup";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.Title: Translations
            ui.Provider: Provider
            ui.ApiKey: API key
            ui.Region: Region
            ui.GoogleSetup: Google applies its free monthly allowance and paid usage to the same Cloud project.
            ui.DeepLFreeSetup: Use a DeepL API Free key.
            ui.DeepLProSetup: Use a DeepL API Pro key.
            ui.AzureSetup: Use a Translator resource key. Enter the region if required by your resource.
            ui.UnavailableAi: Unavailable AI backend
            ui.UnavailableAiSetup: Enable and configure this model or ACP agent in Plugins.
            """,
        ["lt"] = """
            ui.Title: Vertimai
            ui.Provider: Teikėjas
            ui.ApiKey: API raktas
            ui.Region: Regionas
            ui.GoogleSetup: Nemokamas mėnesio limitas ir mokamas naudojimas skaičiuojami tame pačiame „Google Cloud“ projekte.
            ui.DeepLFreeSetup: Naudokite „DeepL API Free“ raktą.
            ui.DeepLProSetup: Naudokite „DeepL API Pro“ raktą.
            ui.AzureSetup: Naudokite „Translator“ ištekliaus raktą. Jei ištekliui reikia regiono, jį įveskite.
            ui.UnavailableAi: DI teikėjas nepasiekiamas
            ui.UnavailableAiSetup: Papildinių skiltyje įjunkite ir sukonfigūruokite šį modelį arba ACP agentą.
            """
    };
}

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
    public const string GoogleWebSetup = Prefix + "GoogleWebSetup";
    public const string DeepLFreeSetup = Prefix + "DeepLFreeSetup";
    public const string DeepLProSetup = Prefix + "DeepLProSetup";
    public const string AzureSetup = Prefix + "AzureSetup";
    public const string UnavailableAi = Prefix + "UnavailableAi";
    public const string UnavailableAiSetup = Prefix + "UnavailableAiSetup";

    public const string TestProvider = Prefix + "TestProvider";
    public const string TestUsage = Prefix + "TestUsage";
    public const string TestRunning = Prefix + "TestRunning";
    public const string TestResultTitle = Prefix + "TestResultTitle";
    public const string TestSucceeded = Prefix + "TestSucceeded";
    public const string TestMissingKey = Prefix + "TestMissingKey";
    public const string TestRejected = Prefix + "TestRejected";
    public const string TestQuota = Prefix + "TestQuota";
    public const string TestNetwork = Prefix + "TestNetwork";
    public const string TestTimeout = Prefix + "TestTimeout";
    public const string TestUnavailable = Prefix + "TestUnavailable";
    public const string TestFailed = Prefix + "TestFailed";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.Title: Translations
            ui.Provider: Provider
            ui.ApiKey: API key
            ui.Region: Region
            ui.GoogleSetup: Google applies its free monthly allowance and paid usage to the same Cloud project.
            ui.GoogleWebSetup: Uses the unofficial Google Translate web endpoint, which needs no API key. Google does not support it publicly; it has no guaranteed availability, stability, or published quota and may change or be blocked at any time.
            ui.DeepLFreeSetup: Use a DeepL API Free key.
            ui.DeepLProSetup: Use a DeepL API Pro key.
            ui.AzureSetup: Use a Translator resource key. Enter the region if required by your resource.
            ui.UnavailableAi: Unavailable AI backend
            ui.UnavailableAiSetup: Enable and configure this model or ACP agent in Plugins.
            ui.TestProvider: Test
            ui.TestUsage: The test sends a short sample translation request, which may use your provider quota or incur charges.
            ui.TestRunning: Testing the translation provider…
            ui.TestResultTitle: Translation test
            ui.TestSucceeded: The provider translated the sample successfully.
            ui.TestMissingKey: Enter an API key to test this provider.
            ui.TestRejected: The provider rejected the request. Check the API key, account permissions, and region if required.
            ui.TestQuota: The provider reported a usage or rate limit. Check your quota or try again later.
            ui.TestNetwork: Could not reach the provider. Check your network connection and try again.
            ui.TestTimeout: The test timed out. Check your connection or try again later.
            ui.TestUnavailable: This AI target is unavailable. Enable and configure it in Plugins.
            ui.TestFailed: The provider did not return a usable translation. Check its configuration and service status, then try again.
            """,
        ["lt"] = """
            ui.Title: Vertimai
            ui.Provider: Teikėjas
            ui.ApiKey: API raktas
            ui.Region: Regionas
            ui.GoogleSetup: Nemokamas mėnesio limitas ir mokamas naudojimas skaičiuojami tame pačiame „Google Cloud“ projekte.
            ui.GoogleWebSetup: Naudojama neoficiali „Google Translate“ žiniatinklio sąsaja, kuriai nereikia API rakto. „Google“ viešai jos nepalaiko; nėra garantuoto prieinamumo, stabilumo ar paskelbtos kvotos, ji bet kada gali pasikeisti ar būti užblokuota.
            ui.DeepLFreeSetup: Naudokite „DeepL API Free“ raktą.
            ui.DeepLProSetup: Naudokite „DeepL API Pro“ raktą.
            ui.AzureSetup: Naudokite „Translator“ ištekliaus raktą. Jei ištekliui reikia regiono, jį įveskite.
            ui.UnavailableAi: DI teikėjas nepasiekiamas
            ui.UnavailableAiSetup: Papildinių skiltyje įjunkite ir sukonfigūruokite šį modelį arba ACP agentą.
            ui.TestProvider: Išbandyti
            ui.TestUsage: Bandymas siunčia trumpą vertimo užklausą, kuri gali sumažinti teikėjo kvotą arba būti apmokestinta.
            ui.TestRunning: Bandomas vertimo teikėjas…
            ui.TestResultTitle: Vertimo bandymas
            ui.TestSucceeded: Teikėjas sėkmingai išvertė bandomąjį tekstą.
            ui.TestMissingKey: Norėdami išbandyti šį teikėją, įveskite API raktą.
            ui.TestRejected: Teikėjas atmetė užklausą. Patikrinkite API raktą, paskyros leidimus ir regioną, jei jo reikia.
            ui.TestQuota: Teikėjas pranešė apie naudojimo arba užklausų dažnio ribą. Patikrinkite kvotą arba bandykite vėliau.
            ui.TestNetwork: Nepavyko pasiekti teikėjo. Patikrinkite tinklo ryšį ir bandykite dar kartą.
            ui.TestTimeout: Baigėsi bandymo laukimo laikas. Patikrinkite ryšį arba bandykite vėliau.
            ui.TestUnavailable: Šis DI teikėjas nepasiekiamas. Įjunkite ir sukonfigūruokite jį papildinių skiltyje.
            ui.TestFailed: Teikėjas negrąžino tinkamo vertimo. Patikrinkite jo konfigūraciją ir paslaugos būseną, tada bandykite dar kartą.
            """
    };
}

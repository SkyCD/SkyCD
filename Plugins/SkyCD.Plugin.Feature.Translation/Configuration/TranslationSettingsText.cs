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
    public const string GoogleSetupLink = Prefix + "GoogleSetupLink";
    public const string GoogleWebSetup = Prefix + "GoogleWebSetup";
    public const string DeepLFreeSetup = Prefix + "DeepLFreeSetup";
    public const string DeepLProSetup = Prefix + "DeepLProSetup";
    public const string DeepLSetupLink = Prefix + "DeepLSetupLink";
    public const string AzureSetup = Prefix + "AzureSetup";
    public const string AzureSetupLink = Prefix + "AzureSetupLink";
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
            ui.GoogleSetup: Create a Google Cloud project, enable the Cloud Translation API and a billing account, then create an API key in the Google Cloud console. Google applies a free monthly translation allowance; usage beyond it is billed.
            ui.GoogleSetupLink: Open Google Cloud API credentials
            ui.GoogleWebSetup: Uses the unofficial Google Translate web endpoint, which needs no API key. Google does not support it publicly; it has no guaranteed availability, stability, or published quota and may change or be blocked at any time.
            ui.DeepLFreeSetup: Create a free DeepL account, then copy your API key from the DeepL API keys page in your account. The Free plan has a monthly character limit and needs no billing details.
            ui.DeepLProSetup: Subscribe to DeepL API Pro, a paid plan billed per character, then copy your API key from the DeepL API keys page in your account.
            ui.DeepLSetupLink: Open DeepL API keys
            ui.AzureSetup: Create a Translator resource in the Azure portal, which requires an Azure subscription with billing enabled, then copy one of its keys. Enter the resource region if your resource uses one.
            ui.AzureSetupLink: Open Azure Translator resource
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
            ui.GoogleSetup: Sukurkite „Google Cloud“ projektą, įjunkite „Cloud Translation“ API ir atsiskaitymo paskyrą, tada „Google Cloud“ konsolėje sukurkite API raktą. „Google“ taiko nemokamą mėnesio vertimo limitą, o už naudojimą virš jo imamas mokestis.
            ui.GoogleSetupLink: Atidaryti „Google Cloud“ API kredencialus
            ui.GoogleWebSetup: Naudojama neoficiali „Google Translate“ žiniatinklio sąsaja, kuriai nereikia API rakto. „Google“ viešai jos nepalaiko; nėra garantuoto prieinamumo, stabilumo ar paskelbtos kvotos, ji bet kada gali pasikeisti ar būti užblokuota.
            ui.DeepLFreeSetup: Sukurkite nemokamą „DeepL“ paskyrą ir savo paskyros „DeepL API“ raktų puslapyje nusikopijuokite API raktą. Nemokamas planas turi mėnesio simbolių limitą ir nereikalauja atsiskaitymo duomenų.
            ui.DeepLProSetup: Prenumeruokite „DeepL API Pro“ – mokamą planą, atsiskaitomą už simbolius, tada savo paskyros „DeepL API“ raktų puslapyje nusikopijuokite API raktą.
            ui.DeepLSetupLink: Atidaryti „DeepL API“ raktus
            ui.AzureSetup: „Azure“ portale sukurkite „Translator“ išteklį, tam reikia „Azure“ prenumeratos su įjungtu atsiskaitymu, tada nusikopijuokite vieną jo raktų. Jei jūsų išteklius naudoja regioną, jį įveskite.
            ui.AzureSetupLink: Atidaryti „Azure Translator“ išteklių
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

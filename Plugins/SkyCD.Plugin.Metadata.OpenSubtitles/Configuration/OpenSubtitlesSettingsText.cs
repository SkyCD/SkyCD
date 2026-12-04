using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;

internal static class OpenSubtitlesSettingsText
{
    private const string Prefix = "plugins.skycd.metadata-opensubtitles.ui.";

    public const string ApiKey = Prefix + "ApiKey";
    public const string Instructions = Prefix + "Instructions";
    public const string ApiConsumers = Prefix + "ApiConsumers";
    public const string SaveFailed = Prefix + "SaveFailed";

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
    public const string TestFailed = Prefix + "TestFailed";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.ApiKey: OpenSubtitles API key
            ui.Instructions: |-
              SkyCD needs an API key to search OpenSubtitles for matching subtitles.
              1. Open the link below and sign in or create an OpenSubtitles account.
              2. On the API Consumers page, register SkyCD as an app and copy the key it gives you.
              3. Paste the key into the OpenSubtitles API key field above. Select Test to check it, then select Save.
            ui.ApiConsumers: Get an OpenSubtitles API key
            ui.SaveFailed: The OpenSubtitles API key could not be saved.
            ui.TestProvider: Test
            ui.TestUsage: The test sends a short OpenSubtitles search request, which may use your API quota.
            ui.TestRunning: Testing the OpenSubtitles API key…
            ui.TestResultTitle: OpenSubtitles test
            ui.TestSucceeded: OpenSubtitles accepted the API key.
            ui.TestMissingKey: Enter an API key to test it.
            ui.TestRejected: OpenSubtitles rejected the request. Check the API key and account status.
            ui.TestQuota: OpenSubtitles reported a usage or rate limit. Check your quota or try again later.
            ui.TestNetwork: Could not reach OpenSubtitles. Check your network connection and try again.
            ui.TestTimeout: The test timed out. Check your connection or try again later.
            ui.TestFailed: OpenSubtitles did not complete the request successfully. Check the service status and try again.
            """,
        ["lt"] = """
            ui.ApiKey: „OpenSubtitles“ API raktas
            ui.Instructions: |-
              „SkyCD“ reikia API rakto, kad galėtų ieškoti tinkamų subtitrų svetainėje „OpenSubtitles“.
              1. Atverkite toliau pateiktą nuorodą ir prisijunkite arba susikurkite „OpenSubtitles“ paskyrą.
              2. Puslapyje „API Consumers“ užregistruokite „SkyCD“ kaip programą ir nukopijuokite gautą raktą.
              3. Įklijuokite raktą į aukščiau esantį „OpenSubtitles“ API rakto lauką. Paspauskite „Išbandyti“, tada „Įrašyti“.
            ui.ApiConsumers: Atverti „OpenSubtitles“ rakto kūrimo puslapį
            ui.SaveFailed: Nepavyko įrašyti „OpenSubtitles“ API rakto.
            ui.TestProvider: Išbandyti
            ui.TestUsage: Bandymas siunčia trumpą „OpenSubtitles“ paieškos užklausą, kuri gali sumažinti jūsų API kvotą.
            ui.TestRunning: Bandomas „OpenSubtitles“ API raktas…
            ui.TestResultTitle: „OpenSubtitles“ bandymas
            ui.TestSucceeded: „OpenSubtitles“ priėmė API raktą.
            ui.TestMissingKey: Norėdami išbandyti, įveskite API raktą.
            ui.TestRejected: „OpenSubtitles“ atmetė užklausą. Patikrinkite API raktą ir paskyros būseną.
            ui.TestQuota: „OpenSubtitles“ pranešė apie naudojimo arba užklausų dažnio ribą. Patikrinkite kvotą arba bandykite vėliau.
            ui.TestNetwork: Nepavyko pasiekti „OpenSubtitles“. Patikrinkite tinklo ryšį ir bandykite dar kartą.
            ui.TestTimeout: Baigėsi bandymo laukimo laikas. Patikrinkite ryšį arba bandykite vėliau.
            ui.TestFailed: „OpenSubtitles“ sėkmingai neįvykdė užklausos. Patikrinkite paslaugos būseną ir bandykite dar kartą.
            """
    };
}

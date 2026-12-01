using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;

internal static class OpenSubtitlesSettingsText
{
    private const string Prefix = "plugins.skycd.metadata-opensubtitles.ui.";

    public const string ApiKey = Prefix + "ApiKey";
    public const string Instructions = Prefix + "Instructions";
    public const string ApiConsumers = Prefix + "ApiConsumers";
    public const string SaveFailed = Prefix + "SaveFailed";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.ApiKey: OpenSubtitles API key
            ui.Instructions: Sign in or create an OpenSubtitles account, then create an API consumer. Copy its API key, paste it above, and click Save.
            ui.ApiConsumers: OpenSubtitles API Consumers
            ui.SaveFailed: The OpenSubtitles API key could not be saved.
            """,
        ["lt"] = """
            ui.ApiKey: „OpenSubtitles“ API raktas
            ui.Instructions: Prisijunkite prie „OpenSubtitles“ paskyros arba ją susikurkite, tada sukurkite API klientą. Nukopijuokite jo API raktą, įklijuokite jį į aukščiau esantį lauką ir spustelėkite „Įrašyti“.
            ui.ApiConsumers: „OpenSubtitles“ API klientai
            ui.SaveFailed: Nepavyko įrašyti „OpenSubtitles“ API rakto.
            """
    };
}

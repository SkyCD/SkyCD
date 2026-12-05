using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.MusicBrainz.Configuration;

internal static class MusicBrainzSettingsText
{
    private const string Prefix = "plugins.skycd.metadata-musicbrainz.ui.";

    public const string Heading = Prefix + "Heading";
    public const string ApplicableMedia = Prefix + "ApplicableMedia";
    public const string RequiredMetadata = Prefix + "RequiredMetadata";
    public const string NetworkUse = Prefix + "NetworkUse";
    public const string Dependency = Prefix + "Dependency";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.Heading: MusicBrainz music lookups
            ui.ApplicableMedia: This plugin matches cataloged music files. It reads the audio metadata that the Audio metadata plugin captured during the scan and asks MusicBrainz for the matching recording.
            ui.RequiredMetadata: A lookup needs the MusicBrainz recording ID captured by the Audio plugin, or both the track title and the artist. Items scanned without that metadata are skipped and no request is sent.
            ui.NetworkUse: Only the recording ID, or the track title and artist, leaves this computer, and only to musicbrainz.org. Requests are limited to one per second, and nothing is sent until a description pass requests online metadata.
            ui.Dependency: The Audio metadata plugin must be installed and enabled. SkyCD keeps this plugin disabled while the Audio plugin is missing or disabled, so MusicBrainz always runs after audio metadata has been scanned.
            """,
        ["lt"] = """
            ui.Heading: „MusicBrainz“ muzikos paieška
            ui.ApplicableMedia: Šis papildinys sutapatina kataloge esančius muzikos failus. Jis naudoja garso metaduomenis, kuriuos skenuojant užfiksavo garso metaduomenų papildinys, ir „MusicBrainz“ svetainėje ieško atitinkančio įrašo.
            ui.RequiredMetadata: Paieškai reikia garso papildinio užfiksuoto „MusicBrainz“ įrašo ID arba kūrinio pavadinimo ir atlikėjo. Elementai, nuskaityti be šių metaduomenų, praleidžiami ir užklausa nesiunčiama.
            ui.NetworkUse: Iš šio kompiuterio išsiunčiamas tik įrašo ID arba kūrinio pavadinimas ir atlikėjas, ir tik į musicbrainz.org. Užklausų dažnis ribojamas iki vienos per sekundę, o duomenys nesiunčiami tol, kol aprašymo generavimas nepaprašo internetinių metaduomenų.
            ui.Dependency: Turi būti įdiegtas ir įjungtas garso metaduomenų papildinys. „SkyCD“ laiko šį papildinį išjungtą, kol garso papildinio nėra arba jis išjungtas, todėl „MusicBrainz“ visada veikia po to, kai nuskaityti garso metaduomenys.
            """
    };
}

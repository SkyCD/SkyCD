using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.OpenLibrary.Configuration;

internal static class OpenLibrarySettingsText
{
    private const string Prefix = "plugins.skycd.metadata-openlibrary.ui.";

    public const string Heading = Prefix + "Heading";
    public const string ApplicableMedia = Prefix + "ApplicableMedia";
    public const string RequiredMetadata = Prefix + "RequiredMetadata";
    public const string NetworkUse = Prefix + "NetworkUse";
    public const string Dependency = Prefix + "Dependency";

    public static IReadOnlyDictionary<string, string> Catalogs { get; } = new Dictionary<string, string>
    {
        ["en"] = """
            ui.Heading: Open Library book lookups
            ui.ApplicableMedia: This plugin matches cataloged ebooks and comics. It reads the ebook metadata captured by the EBook metadata plugin and the comic metadata captured by the EComic metadata plugin, then asks Open Library for the matching work.
            ui.RequiredMetadata: An ebook lookup needs a valid ISBN, or both the title and the authors captured by the EBook plugin. A comic lookup needs the title and writer captured by the EComic plugin. Items scanned without that metadata are skipped and no request is sent.
            ui.NetworkUse: Only the ISBN, or the title and author, leaves this computer, and only to openlibrary.org. Requests are limited to one per second, and nothing is sent until a description pass requests online metadata.
            ui.Dependency: The EBook and EComic metadata plugins must be installed and enabled. SkyCD keeps this plugin disabled while either plugin is missing or disabled, so Open Library always runs after the ebook and comic metadata has been scanned.
            """,
        ["lt"] = """
            ui.Heading: „Open Library“ knygų paieška
            ui.ApplicableMedia: Šis papildinys sutapatina kataloge esančias elektronines knygas ir komiksus. Jis naudoja elektroninių knygų papildinio užfiksuotus metaduomenis ir komiksų papildinio užfiksuotus komiksų metaduomenis, tada „Open Library“ svetainėje ieško atitinkančio kūrinio.
            ui.RequiredMetadata: Elektroninės knygos paieškai reikia galiojančio ISBN arba elektroninių knygų papildinio užfiksuoto pavadinimo ir autorių. Komikso paieškai reikia komiksų papildinio užfiksuoto pavadinimo ir scenaristo. Elementai, nuskaityti be šių metaduomenų, praleidžiami ir užklausa nesiunčiama.
            ui.NetworkUse: Iš šio kompiuterio išsiunčiamas tik ISBN arba pavadinimas ir autorius, ir tik į openlibrary.org. Užklausų dažnis ribojamas iki vienos per sekundę, o duomenys nesiunčiami tol, kol aprašymo generavimas nepaprašo internetinių metaduomenų.
            ui.Dependency: Turi būti įdiegti ir įjungti elektroninių knygų bei komiksų metaduomenų papildiniai. „SkyCD“ laiko šį papildinį išjungtą, kol bent vieno jų nėra arba jis išjungtas, todėl „Open Library“ visada veikia po to, kai nuskaityti elektroninių knygų ir komiksų metaduomenys.
            """
    };
}

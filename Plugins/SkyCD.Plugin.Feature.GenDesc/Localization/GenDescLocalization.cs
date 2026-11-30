using System.Collections.Generic;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Feature.GenDesc.Localization;

/// <summary>English and Lithuanian catalogs for the GenDesc menu, dialog and Options page.</summary>
internal static class GenDescLocalization
{
    private static readonly Dictionary<string, string> English = new()
    {
        ["ui.GenerateNfo"] = "Generate .nfo...",
        ["ui.GenerateDescription"] = "Generate description...",
        ["ui.SaveNfoTitle"] = "Save .nfo file",
        ["ui.DescriptionTitle"] = "Generated description",
        ["ui.Copy"] = "Copy",
        ["ui.Close"] = "Close",
        ["ui.Copied"] = "Copied to clipboard.",
        ["ui.NfoSaved"] = "Wrote {0}.",
        ["ui.NoSelection"] = "Select one local file first.",
        ["ui.FileUnavailable"] = "The selected file is no longer available locally.",
        ["ui.HostUnavailable"] = "This host does not provide the required dialog.",
        ["ui.GenerationFailed"] = "Generation failed: {0}",
        ["ui.SyntaxFailed"] = "The template could not be rendered: {0}",
        ["ui.OptionsGroup"] = "GenDesc templates",
        ["ui.InfoFilesTitle"] = "Info files",
        ["ui.PostDescriptionsTitle"] = "Post descriptions",
        ["ui.OptionsHint"] = "Creates a template for the selected site, category, and language.",
        ["ui.TemplateList"] = "Templates",
        ["ui.Id"] = "ID",
        ["ui.Language"] = "Language",
        ["ui.Version"] = "Version",
        ["ui.MimeTypes"] = "MIME types",
        ["ui.SearchMimeTypes"] = "Search MIME types",
        ["ui.Extensions"] = "Extensions",
        ["ui.Body"] = "Template",
        ["ui.Preview"] = "Preview",
        ["ui.New"] = "New template",
        ["ui.Duplicate"] = "Duplicate template",
        ["ui.Delete"] = "Delete template…",
        ["ui.Import"] = "Import…",
        ["ui.Export"] = "Export template…",
        ["ui.Save"] = "Save",
        ["ui.Reload"] = "Discard edits…",
        ["ui.TemplateActions"] = "Template actions",
        ["ui.ConfirmDelete"] = "Delete the saved template “{0}” now? A built-in template is restored to its default.",
        ["ui.ConfirmDiscard"] = "Discard all unsaved edits on this page and reload templates from disk?",
        ["ui.DraftPending"] = "Draft updated. Use Options Save to keep your changes.",
        ["ui.CategoryMimeHint"] = "Changes apply to every template in this category for the selected site.",
        ["ui.Saved"] = "Template saved.",
        ["ui.Deleted"] = "Template deleted.",
        ["ui.Imported"] = "Template loaded from {0}.",
        ["ui.Exported"] = "Template exported to {0}.",
        ["ui.InvalidId"] = "The template ID must contain only letters, digits, dots, dashes and underscores.",
        ["ui.InvalidMime"] = "Every MIME type must look like type/subtype.",
        ["ui.InvalidExtension"] = "Every extension must look like .mkv.",
        ["ui.EmptyBody"] = "The template is empty.",
        ["ui.MissingSelection"] = "Select a template first.",
        ["ui.NoPicker"] = "No file picker is available here.",
        ["ui.LoadErrors"] = "{0} template file(s) could not be read.",
        ["ui.PreviewFailed"] = "Preview: {0}",
        ["ui.SiteLayout"] = "Site base template",
        ["ui.SiteLayoutHint"] = "Define named blocks here. Start a child template with {{ extends }} to override them.",
        ["ui.NfoPreviewLimited"] = "Preview limited to DOS characters and 80 columns."
    };

    private static readonly Dictionary<string, string> Lithuanian = new()
    {
        ["ui.GenerateNfo"] = "Generuoti .nfo...",
        ["ui.GenerateDescription"] = "Generuoti aprašymą...",
        ["ui.SaveNfoTitle"] = "Išsaugoti .nfo failą",
        ["ui.DescriptionTitle"] = "Sugeneruotas aprašymas",
        ["ui.Copy"] = "Kopijuoti",
        ["ui.Close"] = "Uždaryti",
        ["ui.Copied"] = "Nukopijuota į iškarpinę.",
        ["ui.NfoSaved"] = "Įrašyta {0}.",
        ["ui.NoSelection"] = "Pirmiausia pasirinkite vieną vietinį failą.",
        ["ui.FileUnavailable"] = "Pasirinktas failas nebepasiekiamas vietoje.",
        ["ui.HostUnavailable"] = "Ši aplinka neteikia reikalingo dialogo.",
        ["ui.GenerationFailed"] = "Generavimas nepavyko: {0}",
        ["ui.SyntaxFailed"] = "Šablono atvaizduoti nepavyko: {0}",
        ["ui.OptionsGroup"] = "GenDesc šablonai",
        ["ui.InfoFilesTitle"] = "Info failai",
        ["ui.PostDescriptionsTitle"] = "Skelbimų aprašymai",
        ["ui.OptionsHint"] = "Sukuria pasirinktos svetainės, kategorijos ir kalbos šabloną.",
        ["ui.TemplateList"] = "Šablonai",
        ["ui.Id"] = "ID",
        ["ui.Language"] = "Kalba",
        ["ui.Version"] = "Versija",
        ["ui.MimeTypes"] = "MIME tipai",
        ["ui.SearchMimeTypes"] = "Ieškoti MIME tipų",
        ["ui.Extensions"] = "Plėtiniai",
        ["ui.Body"] = "Šablonas",
        ["ui.Preview"] = "Peržiūra",
        ["ui.New"] = "Naujas šablonas",
        ["ui.Duplicate"] = "Kopijuoti šabloną",
        ["ui.Delete"] = "Pašalinti šabloną…",
        ["ui.Import"] = "Importuoti…",
        ["ui.Export"] = "Eksportuoti šabloną…",
        ["ui.Save"] = "Išsaugoti",
        ["ui.Reload"] = "Atmesti pakeitimus…",
        ["ui.TemplateActions"] = "Šablono veiksmai",
        ["ui.ConfirmDelete"] = "Pašalinti išsaugotą šabloną „{0}“ dabar? Integruotas šablonas bus atkurtas į pradinę būseną.",
        ["ui.ConfirmDiscard"] = "Atmesti visus neišsaugotus šio puslapio pakeitimus ir įkelti šablonus iš disko?",
        ["ui.DraftPending"] = "Juodraštis atnaujintas. Pakeitimus išsaugosite nuostatų lange.",
        ["ui.CategoryMimeHint"] = "Pakeitimai taikomi visiems pasirinktos svetainės šios kategorijos šablonams.",
        ["ui.Saved"] = "Šablonas išsaugotas.",
        ["ui.Deleted"] = "Šablonas pašalintas.",
        ["ui.Imported"] = "Šablonas įkeltas iš {0}.",
        ["ui.Exported"] = "Šablonas eksportuotas į {0}.",
        ["ui.InvalidId"] = "Šablono ID gali turėti tik raides, skaitmenis, taškus, brūkšnelius ir pabraukimus.",
        ["ui.InvalidMime"] = "Kiekvienas MIME tipas turi būti tipo/potipio formos.",
        ["ui.InvalidExtension"] = "Kiekvienas plėtinys turi būti .mkv formos.",
        ["ui.EmptyBody"] = "Šablonas tuščias.",
        ["ui.MissingSelection"] = "Pirmiausia pasirinkite šabloną.",
        ["ui.NoPicker"] = "Čia failų pasirinkimas nepasiekiamas.",
        ["ui.LoadErrors"] = "Nepavyko perskaityti {0} šablono failų.",
        ["ui.PreviewFailed"] = "Peržiūra: {0}",
        ["ui.SiteLayout"] = "Svetainės bazinis šablonas",
        ["ui.SiteLayoutHint"] = "Čia apibrėžkite vardinius blokus. Norėdami juos pakeisti, antrinį šabloną pradėkite eilute {{ extends }}.",
        ["ui.NfoPreviewLimited"] = "Peržiūroje rodomi DOS simboliai ir iki 80 stulpelių."
    };

    public static IReadOnlyDictionary<string, string> Translations => new Dictionary<string, string>
    {
        ["en"] = Serialize(English),
        ["lt"] = Serialize(Lithuanian)
    };

    private static string Serialize(Dictionary<string, string> values) =>
        new SerializerBuilder().Build().Serialize(values);
}

using System.Collections.Generic;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Filter.AiContent.Localization;

/// <summary>English and Lithuanian catalogs for the AI content filter Options page and verdicts.</summary>
internal static class AiContentFilterLocalization
{
    private static readonly Dictionary<string, string> English = new()
    {
        ["ui.PageTitle"] = "AI filtering",
        ["ui.BackendLabel"] = "AI backend",
        ["ui.PromptWatermark"] = "Describe which files to exclude… You can drop files here to insert their names.",
        ["ui.PromptHint"] = "While this prompt is not empty, every added file is sent to the selected AI backend and excluded when the verdict is EXCLUDE.",
        ["ui.NoBackendHint"] = "Install SkyCD.Plugin.Ai.Description or SkyCD.Plugin.Ai.Provider to evaluate this prompt.",
        ["ui.EmptyPromptHint"] = "The prompt is empty, so the filter is off and every file is kept.",
        ["ui.ExcludedReason"] = "Excluded by the AI content filter.",
        ["ui.BackendUnavailable"] = "No AI backend is available.",
        ["ui.EmptyPrompt"] = "The filter prompt is empty.",
        ["ui.UnrecognizedVerdict"] = "The AI verdict was not recognized.",
        ["ui.EvaluationFailed"] = "Evaluation failed: {0}"
    };

    private static readonly Dictionary<string, string> Lithuanian = new()
    {
        ["ui.PageTitle"] = "DI filtravimas",
        ["ui.BackendLabel"] = "DI paslauga",
        ["ui.PromptWatermark"] = "Aprašykite, kuriuos failus atmesti… Čia galite nutempti failus, kad įterptumėte jų pavadinimus.",
        ["ui.PromptHint"] = "Kol ši užklausa nėra tuščia, kiekvienas pridedamas failas siunčiamas pasirinktajai DI paslaugai ir atmetamas, kai verdiktas yra EXCLUDE.",
        ["ui.NoBackendHint"] = "Įdiekite SkyCD.Plugin.Ai.Description arba SkyCD.Plugin.Ai.Provider, kad ši užklausa būtų įvertinta.",
        ["ui.EmptyPromptHint"] = "Užklausa tuščia, todėl filtras išjungtas ir visi failai išlaikomi.",
        ["ui.ExcludedReason"] = "Atmesta DI turinio filtro.",
        ["ui.BackendUnavailable"] = "DI paslauga nepasiekiama.",
        ["ui.EmptyPrompt"] = "Filtro užklausa tuščia.",
        ["ui.UnrecognizedVerdict"] = "DI verdiktas neatpažintas.",
        ["ui.EvaluationFailed"] = "Įvertinti nepavyko: {0}"
    };

    public static IReadOnlyDictionary<string, string> Translations => new Dictionary<string, string>
    {
        ["en"] = Serialize(English),
        ["lt"] = Serialize(Lithuanian)
    };

    private static string Serialize(Dictionary<string, string> values) =>
        new SerializerBuilder().Build().Serialize(values);
}

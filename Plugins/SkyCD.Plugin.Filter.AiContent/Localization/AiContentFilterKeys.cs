using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Filter.AiContent.Localization;

/// <summary>Short localization keys owned by the AI content filter, resolved in <see cref="Namespace"/>.</summary>
public static class AiContentFilterKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(AiContentFilterKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.filter-aicontent";

    public const string PageTitle = "ui.PageTitle";

    public const string BackendLabel = "ui.BackendLabel";

    public const string PromptWatermark = "ui.PromptWatermark";

    public const string PromptHint = "ui.PromptHint";

    public const string NoBackendHint = "ui.NoBackendHint";

    public const string EmptyPromptHint = "ui.EmptyPromptHint";

    public const string ExcludedReason = "ui.ExcludedReason";

    public const string BackendUnavailable = "ui.BackendUnavailable";

    public const string EmptyPrompt = "ui.EmptyPrompt";

    public const string UnrecognizedVerdict = "ui.UnrecognizedVerdict";

    public const string EvaluationFailed = "ui.EvaluationFailed";
}

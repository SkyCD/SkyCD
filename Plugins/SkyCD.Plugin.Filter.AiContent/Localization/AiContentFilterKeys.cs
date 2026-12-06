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

    public const string PageTitle = "window.general.page_title";

    public const string BackendLabel = "window.filter.label";

    public const string PromptWatermark = "window.filter.watermark";

    public const string PromptHint = "window.filter.hint";

    public const string NoBackendHint = "window.general.no_backend_hint";

    public const string EmptyPromptHint = "message.filter.hint";

    public const string ExcludedReason = "message.filter.reason";

    public const string BackendUnavailable = "message.general.backend_unavailable";

    public const string EmptyPrompt = "message.filter.label";

    public const string UnrecognizedVerdict = "message.filter.verdict";

    public const string EvaluationFailed = "message.general.evaluation_failed";
}

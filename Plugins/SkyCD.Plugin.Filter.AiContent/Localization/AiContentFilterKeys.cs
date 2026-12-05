namespace SkyCD.Plugin.Filter.AiContent.Localization;

/// <summary>Localization keys owned by the AI content filter, namespaced to its stable plugin id.</summary>
public static class AiContentFilterKeys
{
    private const string Prefix = "plugins.skycd.filter-aicontent.ui.";

    public const string PageTitle = Prefix + "PageTitle";

    public const string BackendLabel = Prefix + "BackendLabel";

    public const string PromptWatermark = Prefix + "PromptWatermark";

    public const string PromptHint = Prefix + "PromptHint";

    public const string NoBackendHint = Prefix + "NoBackendHint";

    public const string EmptyPromptHint = Prefix + "EmptyPromptHint";

    public const string ExcludedReason = Prefix + "ExcludedReason";

    public const string BackendUnavailable = Prefix + "BackendUnavailable";

    public const string EmptyPrompt = Prefix + "EmptyPrompt";

    public const string UnrecognizedVerdict = Prefix + "UnrecognizedVerdict";

    public const string EvaluationFailed = Prefix + "EvaluationFailed";
}

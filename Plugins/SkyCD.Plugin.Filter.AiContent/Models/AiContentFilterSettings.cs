using System.Collections.Generic;

namespace SkyCD.Plugin.Filter.AiContent.Models;

/// <summary>Persisted AI content filter configuration: the exclusion prompt and the selected AI target.</summary>
public sealed class AiContentFilterSettings
{
    public const string PromptKey = "Prompt";

    public const string TargetIdKey = "TargetId";

    public string Prompt { get; set; } = string.Empty;

    public string TargetId { get; set; } = string.Empty;

    public bool IsActive => AiContentFilterEvaluator.IsPromptActive(Prompt);

    public static AiContentFilterSettings FromSettings(IReadOnlyDictionary<string, string?>? values)
    {
        var settings = new AiContentFilterSettings();
        if (values is null)
        {
            return settings;
        }

        if (values.TryGetValue(PromptKey, out var prompt) && prompt is not null)
        {
            settings.Prompt = prompt;
        }

        if (values.TryGetValue(TargetIdKey, out var targetId) && targetId is not null)
        {
            settings.TargetId = targetId;
        }

        return settings;
    }

    public IReadOnlyDictionary<string, string?> ToSettings() => new Dictionary<string, string?>
    {
        [PromptKey] = Prompt,
        [TargetIdKey] = TargetId
    };
}

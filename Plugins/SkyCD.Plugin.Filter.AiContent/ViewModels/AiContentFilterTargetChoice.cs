namespace SkyCD.Plugin.Filter.AiContent.ViewModels;

/// <summary>One selectable AI text-generation target offered by the installed AI backends.</summary>
public sealed record AiContentFilterTargetChoice(string Id, string DisplayName);

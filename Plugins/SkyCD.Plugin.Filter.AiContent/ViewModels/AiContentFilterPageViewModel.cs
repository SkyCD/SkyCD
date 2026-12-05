using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.Filter.AiContent.Localization;
using SkyCD.Plugin.Filter.AiContent.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Filter.AiContent.ViewModels;

/// <summary>Draft editor for the AI content filter Options page: backend choice plus prompt text.</summary>
public sealed partial class AiContentFilterPageViewModel : ObservableObject
{
    [ObservableProperty] private string prompt = string.Empty;

    [ObservableProperty] private AiContentFilterTargetChoice? selectedTarget;

    [ObservableProperty] private string statusMessage = string.Empty;

    public ObservableCollection<AiContentFilterTargetChoice> Targets { get; } = [];

    public bool HasTargets => Targets.Count > 0;

    public void Load(
        IReadOnlyDictionary<string, string?>? values,
        IReadOnlyList<AiContentFilterTargetChoice> targets)
    {
        var settings = AiContentFilterSettings.FromSettings(values);
        Targets.Clear();
        foreach (var target in targets)
        {
            Targets.Add(target);
        }

        Prompt = settings.Prompt;
        SelectedTarget = Targets.FirstOrDefault(target =>
            string.Equals(target.Id, settings.TargetId, System.StringComparison.OrdinalIgnoreCase))
            ?? Targets.FirstOrDefault();
        RefreshStatus();
        OnPropertyChanged(nameof(HasTargets));
    }

    public IReadOnlyDictionary<string, string?> ToSettings() => new AiContentFilterSettings
    {
        Prompt = Prompt,
        TargetId = SelectedTarget?.Id ?? string.Empty
    }.ToSettings();

    partial void OnPromptChanged(string value) => RefreshStatus();

    private void RefreshStatus()
    {
        StatusMessage = !HasTargets
            ? LocalizationService.Current.Get(AiContentFilterKeys.NoBackendHint)
            : !AiContentFilterEvaluator.IsPromptActive(Prompt)
                ? LocalizationService.Current.Get(AiContentFilterKeys.EmptyPromptHint)
                : LocalizationService.Current.Get(AiContentFilterKeys.PromptHint);
    }
}

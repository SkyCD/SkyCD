using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Media;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    /// <summary>Index of the AI description category; it is appended after the always-present categories.</summary>
    private const int AiDescriptionCategoryIndex = 10;

    public ObservableCollection<AiScanExclusionItemViewModel> AiScanExclusions { get; } = [];

    public ObservableCollection<AiDescriptionImplementationChoice> AiDescriptionImplementations { get; } = [];

    [ObservableProperty] private AiDescriptionImplementationChoice? selectedAiDescriptionImplementation;

    public bool ShowAiDescriptionImplementationSection => AiDescriptionImplementations.Count > 1;

    [ObservableProperty] private AiScanExclusionItemViewModel? selectedAiScanExclusion;

    [ObservableProperty] private string aiDescriptionAlertMessage = string.Empty;

    [ObservableProperty] private int aiScanMaxFileSizeMegabytes = 1024;

    [ObservableProperty] private bool isAiDescriptionAvailable;

    public bool ShowAiDescriptionAlert => !string.IsNullOrWhiteSpace(AiDescriptionAlertMessage);

    public bool IsAiDescriptionCategorySelected => SelectedBuiltInIndex == AiDescriptionCategoryIndex;

    public bool ShowAiDescriptionSection =>
        IsAiDescriptionAvailable &&
        IsAiDescriptionCategorySelected &&
        IsCurrentCategoryVisibleInSearch;

    public event EventHandler? ResetAiScanExclusionsRequested;

    /// <summary>Loads the installed implementations and restores the host-selected one when still available.</summary>
    public void SetAiDescriptionImplementations(IEnumerable<AiDescriptionImplementationChoice> implementations,
        string? selectedId)
    {
        AiDescriptionImplementations.Clear();
        foreach (var implementation in implementations.DistinctBy(
                     static implementation => implementation.Id, StringComparer.OrdinalIgnoreCase))
        {
            AiDescriptionImplementations.Add(implementation);
        }

        SelectedAiDescriptionImplementation = AiDescriptionImplementations.FirstOrDefault(implementation =>
                                                string.Equals(implementation.Id, selectedId,
                                                    StringComparison.OrdinalIgnoreCase))
                                            ?? AiDescriptionImplementations.FirstOrDefault();
        OnPropertyChanged(nameof(ShowAiDescriptionImplementationSection));
    }

    /// <summary>Shows or hides the AI description category; the settings apply only while its plugin is installed.</summary>
    public void SetAiDescriptionAvailable(bool available)
    {
        if (IsAiDescriptionAvailable == available)
        {
            return;
        }

        // The MCP tool page always follows the AI group, so only the AI-dependent page triggers the fallback.
        var aiWasSelected = SelectedBuiltInIndex == AiDescriptionCategoryIndex;
        IsAiDescriptionAvailable = available;
        if (!available && aiWasSelected)
        {
            RefreshCategoriesPreservingSelection(ToolbarCategoryId);
            return;
        }

        RefreshCategoriesPreservingSelection(SelectedSettingCategory?.Id);
        NotifySettingsVisibilityChanged();
    }

    [RelayCommand]
    private void AddAiScanExclusion()
    {
        var candidate = new AiScanExclusionItemViewModel
        {
            MimeType = LocalizationService.Current.Get(AppUiKeys.NewMimeType)
        };
        AiScanExclusions.Add(candidate);
        SelectedAiScanExclusion = candidate;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveAiScanExclusion))]
    private async Task RemoveAiScanExclusionAsync(AiScanExclusionItemViewModel? row)
    {
        if ((row ?? SelectedAiScanExclusion) is not { } candidate)
        {
            return;
        }

        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveAiScanExclusionConfirm, candidate.MimeType)))
        {
            return;
        }

        AiScanExclusions.Remove(candidate);
        SelectedAiScanExclusion = AiScanExclusions.FirstOrDefault();
    }

    [RelayCommand]
    private void ResetAiScanExclusions()
    {
        ResetAiScanExclusionsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void SetAiScanExclusions(IEnumerable<AiScanExclusionDocument>? entries)
    {
        AiScanExclusions.Clear();
        foreach (var entry in (entries ?? [])
                     .Where(static entry => !string.IsNullOrWhiteSpace(entry.MimeType))
                     .Select(AiScanExclusionItemViewModel.FromDocument))
        {
            AiScanExclusions.Add(entry);
        }

        SelectedAiScanExclusion = AiScanExclusions.FirstOrDefault();
        AiDescriptionAlertMessage = string.Empty;
        RemoveAiScanExclusionCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<AiScanExclusionDocument> GetAiScanExclusions()
    {
        return AiScanExclusions
            .Select(static entry => entry.ToDocument())
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.MimeType))
            .ToArray();
    }

    partial void OnSelectedAiScanExclusionChanged(AiScanExclusionItemViewModel? value)
    {
        RemoveAiScanExclusionCommand.NotifyCanExecuteChanged();
    }

    partial void OnAiDescriptionAlertMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowAiDescriptionAlert));
    }

    partial void OnAiScanMaxFileSizeMegabytesChanged(int value)
    {
        if (value < 1)
        {
            AiScanMaxFileSizeMegabytes = 1;
        }
    }

    partial void OnIsAiDescriptionAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(SettingCategories));
    }

    private bool CanRemoveAiScanExclusion(AiScanExclusionItemViewModel? row)
    {
        return (row ?? SelectedAiScanExclusion) is not null;
    }
}

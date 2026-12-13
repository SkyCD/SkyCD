using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    public ObservableCollection<ScanExclusionRuleItemViewModel> ScanExclusionRules { get; } = [];

    public ObservableCollection<string> HiddenSystemPolicyOptions { get; } = [];

    /// <summary>Combo box order; a cleared selection keeps <see cref="HiddenSystemFilePolicy.Include"/>.</summary>
    private static readonly HiddenSystemFilePolicy[] HiddenSystemPolicyChoices =
    [
        HiddenSystemFilePolicy.SkipHidden,
        HiddenSystemFilePolicy.SkipSystem,
        HiddenSystemFilePolicy.SkipHiddenAndSystem
    ];

    public ObservableCollection<string> ScanConcurrencyModeOptions { get; } = [];

    [ObservableProperty] private ScanExclusionRuleItemViewModel? selectedScanExclusionRule;

    [ObservableProperty] private string scanAlertMessage = string.Empty;

    [ObservableProperty] private bool skipSymbolicLinks;

    /// <summary>Combo box position; -1 means the selection is cleared, which behaves like Include.</summary>
    [ObservableProperty] private int selectedHiddenSystemPolicyIndex = -1;

    [ObservableProperty] private bool skipRecycleBins = true;

    [ObservableProperty] private bool skipWellKnownSystemFolders = true;

    [ObservableProperty] private bool skipEmptyFolders;

    [ObservableProperty] private bool skipOnlineOnlyCloudFiles;

    [ObservableProperty] private bool includeMetadata = true;

    [ObservableProperty] private bool showScanErrorsAfterScan = true;

    [ObservableProperty] private bool saveScanErrorsToComments;

    [ObservableProperty] private bool ejectMediaAfterScan;

    [ObservableProperty] private bool activateMainWindowAfterScan;

    [ObservableProperty] private bool playSoundAfterScan;

    [ObservableProperty] private int selectedScanConcurrencyModeIndex = -1;

    [ObservableProperty] private decimal scanConcurrencyManualWorkers = 2;

    [ObservableProperty] private decimal scanConcurrencyCpuSharePercent = 80;

    [ObservableProperty] private decimal scanConcurrencyLoadShrinkPercent = 70;

    [ObservableProperty] private decimal scanConcurrencyLoadSuspendPercent = 85;

    [ObservableProperty] private bool isMediaEjectionSupported = true;

    /// <summary>True when the worker count is an explicit user value instead of automatic.</summary>
    public bool IsManualScanConcurrency => SelectedScanConcurrencyModeIndex == 1;

    /// <summary>Explains where media ejection applies, or why the option is unavailable on this platform.</summary>
    public string MediaEjectionSupportHint => LocalizationService.Current.Get(
        IsMediaEjectionSupported ? AppUiKeys.MediaEjectionSupported : AppUiKeys.MediaEjectionUnsupported);

    /// <summary>Disables the eject option where the platform cannot eject media; the persisted value stays untouched.</summary>
    public void SetMediaEjectionSupported(bool supported) => IsMediaEjectionSupported = supported;

    public bool ShowScanAlert => !string.IsNullOrWhiteSpace(ScanAlertMessage);

    public bool IsOnlineOnlyCloudFilesOptionVisible => OperatingSystem.IsWindows();

    public bool HasHiddenSystemPolicySelection => SelectedHiddenSystemPolicyIndex >= 0;

    [RelayCommand(CanExecute = nameof(CanClearHiddenSystemPolicy))]
    private void ClearHiddenSystemPolicy() => SelectedHiddenSystemPolicyIndex = -1;

    private bool CanClearHiddenSystemPolicy() => HasHiddenSystemPolicySelection;

    /// <summary>General scan behaviour is top-level. Index 6 stays so legacy Options tab restoration still opens it.</summary>
    public const string ScanCategoryId = "scan";

    public const int ScanCategoryIndex = 6;

    /// <summary>Attribute-based skips stay grouped with the name rules as the scan exclusion pages.</summary>
    public const string ScanExclusionsCategoryId = "scan-exclusions";

    public const int ScanExclusionsCategoryIndex = 17;

    /// <summary>Fresh indexes so the pinned built-in sequence of the other pages stays unchanged.</summary>
    public const string ScanRulesCategoryId = "scan-rules";

    public const int ScanRulesCategoryIndex = 14;

    public const string ScanCompletionCategoryId = "scan-completion";

    public const int ScanCompletionCategoryIndex = 15;

    /// <summary>Metadata collection for newly found items lives with the other scan event pages.</summary>
    public const string ScanNewItemCategoryId = "scan-new-item";

    public const int ScanNewItemCategoryIndex = 18;

    /// <summary>Worker and CPU controls are performance limits, not exclusion rules.</summary>
    public const string ScanPerformanceCategoryId = "scan-performance";

    public const int ScanPerformanceCategoryIndex = 16;

    public bool IsScanCategorySelected => SelectedBuiltInIndex == ScanCategoryIndex;

    public bool ShowScanSection => IsScanCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool IsScanExclusionsCategorySelected => SelectedBuiltInIndex == ScanExclusionsCategoryIndex;

    public bool ShowScanExclusionsSection => IsScanExclusionsCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool IsScanRulesCategorySelected => SelectedBuiltInIndex == ScanRulesCategoryIndex;

    public bool ShowScanRulesSection => IsScanRulesCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool IsScanCompletionCategorySelected => SelectedBuiltInIndex == ScanCompletionCategoryIndex;

    public bool ShowScanCompletionSection => IsScanCompletionCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool IsScanNewItemCategorySelected => SelectedBuiltInIndex == ScanNewItemCategoryIndex;

    public bool ShowScanNewItemSection => IsScanNewItemCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool IsScanPerformanceCategorySelected => SelectedBuiltInIndex == ScanPerformanceCategoryIndex;

    public bool ShowScanPerformanceSection => IsScanPerformanceCategorySelected && IsCurrentCategoryVisibleInSearch;

    /// <summary>The blank-pattern alert lives on the rules page, so Save reveals that page.</summary>
    public void RevealScanRulesPage()
    {
        if (!FilteredSettingCategories.Any(category => category.Id == ScanRulesCategoryId))
        {
            SettingsSearchText = string.Empty;
        }

        SelectedSettingCategory = SettingCategories.First(category => category.Id == ScanRulesCategoryId);
    }

    public event EventHandler? ResetScanExclusionRulesRequested;

    [RelayCommand]
    private void AddScanExclusionRule()
    {
        var candidate = new ScanExclusionRuleItemViewModel
        {
            Pattern = LocalizationService.Current.Get(AppUiKeys.NewRule),
            EntryTypeIndex = (int)ScanEntryType.Both
        };
        ScanExclusionRules.Add(candidate);
        SelectedScanExclusionRule = candidate;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveScanExclusionRule))]
    private async Task RemoveScanExclusionRuleAsync(ScanExclusionRuleItemViewModel? row)
    {
        if ((row ?? SelectedScanExclusionRule) is not { } candidate)
        {
            return;
        }

        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveScanExclusionConfirm, candidate.Pattern)))
        {
            return;
        }

        ScanExclusionRules.Remove(candidate);
        SelectedScanExclusionRule = ScanExclusionRules.FirstOrDefault();
    }

    [RelayCommand]
    private void ResetScanExclusionRules()
    {
        ResetScanExclusionRulesRequested?.Invoke(this, EventArgs.Empty);
    }

    public void SetScanExclusionRules(IEnumerable<ScanExclusionRuleDocument>? rules)
    {
        ScanExclusionRules.Clear();
        foreach (var rule in (rules ?? [])
                     .Where(static rule => !string.IsNullOrWhiteSpace(rule.Pattern))
                     .Select(ScanExclusionRuleItemViewModel.FromDocument))
        {
            ScanExclusionRules.Add(rule);
        }

        SelectedScanExclusionRule = ScanExclusionRules.FirstOrDefault();
        ScanAlertMessage = string.Empty;
        RemoveScanExclusionRuleCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<ScanExclusionRuleDocument> GetScanExclusionRules()
    {
        return ScanExclusionRules
            .Select(static rule => rule.ToDocument())
            .Where(static rule => !string.IsNullOrWhiteSpace(rule.Pattern))
            .ToArray();
    }

    public void SetScanOptions(ScanSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SkipSymbolicLinks = settings.SkipSymbolicLinks;
        SelectedHiddenSystemPolicyIndex = Array.IndexOf(
            HiddenSystemPolicyChoices,
            ScanSettingsApplicator.ParseHiddenSystemFilePolicy(settings.HiddenSystemFilePolicy));
        SkipRecycleBins = settings.SkipRecycleBins;
        SkipWellKnownSystemFolders = settings.SkipWellKnownSystemFolders;
        SkipEmptyFolders = settings.SkipEmptyFolders;
        SkipOnlineOnlyCloudFiles = settings.SkipOnlineOnlyCloudFiles;
        IncludeMetadata = settings.IncludeMetadata;
        ShowScanErrorsAfterScan = settings.ShowScanErrorsAfterScan;
        SaveScanErrorsToComments = settings.SaveScanErrorsToComments;
        EjectMediaAfterScan = settings.EjectMediaAfterScan;
        ActivateMainWindowAfterScan = settings.ActivateMainWindowAfterScan;
        PlaySoundAfterScan = settings.PlaySoundAfterScan;
        SelectedScanConcurrencyModeIndex =
            ScanSettingsApplicator.ParseConcurrencyMode(settings.ScanConcurrencyMode) == ScanConcurrencyMode.Manual ? 1 : 0;
        ScanConcurrencyManualWorkers = Math.Clamp(settings.ScanConcurrencyManualWorkers, 1, ScanTraversalOptions.AbsoluteMaxConcurrency);
        ScanConcurrencyCpuSharePercent = Math.Clamp(settings.ScanConcurrencyCpuSharePercent, 1, 100);
        ScanConcurrencyLoadShrinkPercent = Math.Clamp(settings.ScanConcurrencyLoadShrinkPercent, 1, 99);
        ScanConcurrencyLoadSuspendPercent = Math.Clamp(settings.ScanConcurrencyLoadSuspendPercent, 2, 100);
    }

    public ScanSettingsSnapshot GetScanOptions()
    {
        var workers = (int)Math.Round(ScanConcurrencyManualWorkers);
        var cpuShare = (int)Math.Round(ScanConcurrencyCpuSharePercent);
        var shrink = Math.Clamp((int)Math.Round(ScanConcurrencyLoadShrinkPercent), 1, 99);
        var suspend = Math.Clamp((int)Math.Round(ScanConcurrencyLoadSuspendPercent), shrink + 1, 100);

        var hiddenSystemPolicy =
            SelectedHiddenSystemPolicyIndex >= 0 && SelectedHiddenSystemPolicyIndex < HiddenSystemPolicyChoices.Length
                ? HiddenSystemPolicyChoices[SelectedHiddenSystemPolicyIndex]
                : HiddenSystemFilePolicy.Include;

        return new ScanSettingsSnapshot(
            SkipSymbolicLinks,
            ScanSettingsApplicator.ToHiddenSystemFilePolicyString(hiddenSystemPolicy),
            SkipRecycleBins,
            SkipWellKnownSystemFolders,
            SkipEmptyFolders,
            SkipOnlineOnlyCloudFiles,
            IncludeMetadata,
            ShowScanErrorsAfterScan,
            SaveScanErrorsToComments,
            EjectMediaAfterScan,
            ActivateMainWindowAfterScan,
            PlaySoundAfterScan,
            ScanSettingsApplicator.ToConcurrencyModeString(
                SelectedScanConcurrencyModeIndex == 1 ? ScanConcurrencyMode.Manual : ScanConcurrencyMode.Automatic),
            Math.Clamp(workers, 1, ScanTraversalOptions.AbsoluteMaxConcurrency),
            Math.Clamp(cpuShare, 1, 100),
            shrink,
            suspend);
    }

    partial void OnIsMediaEjectionSupportedChanged(bool value)
    {
        OnPropertyChanged(nameof(MediaEjectionSupportHint));
    }

    partial void OnSelectedScanExclusionRuleChanged(ScanExclusionRuleItemViewModel? value)
    {
        RemoveScanExclusionRuleCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedScanConcurrencyModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsManualScanConcurrency));
    }

    partial void OnSelectedHiddenSystemPolicyIndexChanged(int value)
    {
        OnPropertyChanged(nameof(HasHiddenSystemPolicySelection));
        ClearHiddenSystemPolicyCommand.NotifyCanExecuteChanged();
    }

    partial void OnScanAlertMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowScanAlert));
    }

    private bool CanRemoveScanExclusionRule(ScanExclusionRuleItemViewModel? row)
    {
        return (row ?? SelectedScanExclusionRule) is not null;
    }

    private void RefreshScanLocalization()
    {
        HiddenSystemPolicyOptions.Clear();
        HiddenSystemPolicyOptions.Add(LocalizationService.Current.Get(AppUiKeys.HiddenSystemPolicySkipHidden));
        HiddenSystemPolicyOptions.Add(LocalizationService.Current.Get(AppUiKeys.HiddenSystemPolicySkipSystem));
        HiddenSystemPolicyOptions.Add(LocalizationService.Current.Get(AppUiKeys.HiddenSystemPolicySkipHiddenAndSystem));
        var previousScanConcurrencyModeIndex = SelectedScanConcurrencyModeIndex;
        ScanConcurrencyModeOptions.Clear();
        ScanConcurrencyModeOptions.Add(LocalizationService.Current.Get(AppUiKeys.ScanConcurrencyAutomatic));
        ScanConcurrencyModeOptions.Add(LocalizationService.Current.Get(AppUiKeys.ScanConcurrencyManual));
        SelectedScanConcurrencyModeIndex = previousScanConcurrencyModeIndex is >= 0 and < 2
            ? previousScanConcurrencyModeIndex
            : 0;
        OnPropertyChanged(nameof(MediaEjectionSupportHint));
    }
}

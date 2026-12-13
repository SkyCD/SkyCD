using SkyCD.Presentation.Localization;
using System;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class OptionsDialogViewModelScanPagesTests
{
    [Fact]
    public void ScanGroup_ExposesOnlyTheExclusionPages()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var categories = vm.SettingCategories.ToList();
        var exclusions = categories.FindIndex(category => category.Id == OptionsDialogViewModel.ScanExclusionsCategoryId);
        var children = categories.Skip(exclusions).Take(2).ToArray();

        Assert.Equal(
            [
                OptionsDialogViewModel.ScanExclusionsCategoryId,
                OptionsDialogViewModel.ScanRulesCategoryId
            ],
            children.Select(category => category.Id));
        Assert.Equal(
            [
                OptionsDialogViewModel.ScanExclusionsCategoryIndex,
                OptionsDialogViewModel.ScanRulesCategoryIndex
            ],
            children.Select(category => category.BuiltInIndex));
        Assert.All(children, category => Assert.Equal(
            LocalizationService.Current.Get(AppUiKeys.ScanExclusions), category.Group));
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.ExclusionByAttributes), children[0].Title);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.ExclusionByScanName), children[1].Title);

        var header = Assert.Single(vm.SidebarEntries, entry =>
            entry.IsGroupHeader && entry.Title == LocalizationService.Current.Get(AppUiKeys.ScanExclusions));
        var sidebarChildren = vm.SidebarEntries.Skip(vm.SidebarEntries.IndexOf(header) + 1)
            .TakeWhile(entry => entry.Depth > 0)
            .ToList();
        Assert.Equal(children.Select(category => category.Id), sidebarChildren.Select(entry => entry.Category?.Id));
        Assert.All(sidebarChildren, child => Assert.Equal(1, child.Depth));
    }

    [Fact]
    public void ScanSettings_IsTopLevelAndKeepsTheGeneralOptions()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var settings = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanCategoryId);

        Assert.Equal(OptionsDialogViewModel.ScanCategoryIndex, settings.BuiltInIndex);
        Assert.Null(settings.Group);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.ScanSettings), settings.Title);

        vm.SelectedSettingCategory = settings;

        Assert.Equal(settings.Title, vm.CurrentCategoryPath);
        Assert.True(vm.ShowScanSection);
        Assert.False(vm.ShowScanExclusionsSection);

        vm.IncludeMetadata = true;
        vm.ShowScanErrorsAfterScan = false;
        vm.SaveScanErrorsToComments = true;

        var options = vm.GetScanOptions();
        Assert.True(options.IncludeMetadata);
        Assert.False(options.ShowScanErrorsAfterScan);
        Assert.True(options.SaveScanErrorsToComments);
    }

    [Fact]
    public void ScanCompletion_IsChildOfEventsAndShowsItsBreadcrumb()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var eventsGroup = LocalizationService.Current.Get(AppUiKeys.EventsGroup);
        var header = vm.SidebarEntries.Single(entry => entry.IsGroupHeader &&
            entry.Title == eventsGroup);
        var completion = vm.SidebarEntries[vm.SidebarEntries.IndexOf(header) + 1];

        Assert.False(completion.IsGroupHeader);
        Assert.Equal(1, completion.Depth);
        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, completion.Category?.Id);
        Assert.Equal(eventsGroup, completion.Category?.Group);

        vm.SelectedSidebarEntry = completion;

        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryIndex,
            vm.SelectedSettingCategory?.BuiltInIndex);
        Assert.Equal($"{eventsGroup}  >  {LocalizationService.Current.Get(AppUiKeys.ScanCompletionPage)}",
            vm.CurrentCategoryPath);
        Assert.True(vm.ShowScanCompletionSection);
    }

    [Fact]
    public void RestoreSettingCategory_ResolvesScanCompletionById()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.RestoreSettingCategory(OptionsDialogViewModel.ScanCompletionCategoryId, legacyTabIndex: 0);

        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, vm.SelectedSettingCategory?.Id);
        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, vm.SelectedSidebarEntry?.Category?.Id);
        Assert.True(vm.ShowScanCompletionSection);
    }

    [Fact]
    public void ScanNewItem_IsChildOfEventsAndShowsItsBreadcrumb()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var eventsGroup = LocalizationService.Current.Get(AppUiKeys.EventsGroup);
        var header = vm.SidebarEntries.Single(entry => entry.IsGroupHeader &&
            entry.Title == eventsGroup);
        var newItem = vm.SidebarEntries[vm.SidebarEntries.IndexOf(header) + 2];

        Assert.False(newItem.IsGroupHeader);
        Assert.Equal(1, newItem.Depth);
        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, newItem.Category?.Id);
        Assert.Equal(eventsGroup, newItem.Category?.Group);

        vm.SelectedSidebarEntry = newItem;

        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryIndex,
            vm.SelectedSettingCategory?.BuiltInIndex);
        Assert.Equal($"{eventsGroup}  >  {LocalizationService.Current.Get(AppUiKeys.ScanNewItemPage)}",
            vm.CurrentCategoryPath);
        Assert.True(vm.ShowScanNewItemSection);
    }

    [Fact]
    public void RestoreSettingCategory_ResolvesScanNewItemById()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.RestoreSettingCategory(OptionsDialogViewModel.ScanNewItemCategoryId, legacyTabIndex: 0);

        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, vm.SelectedSettingCategory?.Id);
        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, vm.SelectedSidebarEntry?.Category?.Id);
        Assert.True(vm.ShowScanNewItemSection);
    }

    [Fact]
    public void Search_FindsTheNewItemPageByTitle()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.SettingsSearchText = "new item";

        var newItem = Assert.Single(vm.FilteredSettingCategories);
        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, newItem.Id);
        var entry = Assert.Single(vm.SidebarEntries, item => !item.IsGroupHeader);
        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, entry.Category?.Id);
        Assert.Equal(OptionsDialogViewModel.ScanNewItemCategoryId, vm.SelectedSettingCategory?.Id);
    }

    [Fact]
    public void SelectingScanHeader_OpensTheAttributeExclusionsPage()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var group = LocalizationService.Current.Get(AppUiKeys.ScanExclusions);
        var header = vm.SidebarEntries.Single(entry => entry.IsGroupHeader && entry.Title == group);

        vm.SelectedSidebarEntry = header;

        Assert.Equal(OptionsDialogViewModel.ScanExclusionsCategoryId, vm.SelectedSettingCategory?.Id);
        Assert.Equal($"{group}  >  {LocalizationService.Current.Get(AppUiKeys.ExclusionByAttributes)}",
            vm.CurrentCategoryPath);
        Assert.NotEqual($"{group}  >  {group}", vm.CurrentCategoryPath);
        Assert.True(vm.ShowScanExclusionsSection);
        Assert.False(vm.ShowScanSection);
        Assert.False(vm.ShowScanRulesSection);
        Assert.False(vm.ShowScanCompletionSection);
        Assert.False(vm.ShowScanNewItemSection);
        Assert.False(vm.ShowScanPerformanceSection);
    }

    [Theory]
    [InlineData(OptionsDialogViewModel.ScanCategoryId, true, false, false, false, false, false)]
    [InlineData(OptionsDialogViewModel.ScanExclusionsCategoryId, false, true, false, false, false, false)]
    [InlineData(OptionsDialogViewModel.ScanRulesCategoryId, false, false, true, false, false, false)]
    [InlineData(OptionsDialogViewModel.ScanCompletionCategoryId, false, false, false, true, false, false)]
    [InlineData(OptionsDialogViewModel.ScanNewItemCategoryId, false, false, false, false, true, false)]
    [InlineData(OptionsDialogViewModel.ScanPerformanceCategoryId, false, false, false, false, false, true)]
    public void EachScanPage_ShowsOnlyItsSection(string id, bool settings, bool exclusions, bool rules, bool completion,
        bool newItem, bool performance)
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == id);

        Assert.Equal(settings, vm.ShowScanSection);
        Assert.Equal(exclusions, vm.ShowScanExclusionsSection);
        Assert.Equal(rules, vm.ShowScanRulesSection);
        Assert.Equal(completion, vm.ShowScanCompletionSection);
        Assert.Equal(newItem, vm.ShowScanNewItemSection);
        Assert.Equal(performance, vm.ShowScanPerformanceSection);
        Assert.True(vm.HasVisibleCategoryContent);
    }

    [Fact]
    public void ScanPerformance_IsTopLevelAndKeepsWorkerAndCpuSettings()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        var performance = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanPerformanceCategoryId);

        Assert.Equal(OptionsDialogViewModel.ScanPerformanceCategoryIndex, performance.BuiltInIndex);
        Assert.Null(performance.Group);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.ScanConcurrencyHeader), performance.Title);

        vm.SelectedSettingCategory = performance;

        Assert.Equal(performance.Title, vm.CurrentCategoryPath);
        Assert.True(vm.ShowScanPerformanceSection);
        Assert.Equal(2, vm.ScanConcurrencyModeOptions.Count);
        Assert.Equal(0, vm.SelectedScanConcurrencyModeIndex);
        Assert.False(vm.IsManualScanConcurrency);
        Assert.Equal(80, vm.ScanConcurrencyCpuSharePercent);
        Assert.Equal(70, vm.ScanConcurrencyLoadShrinkPercent);
        Assert.Equal(85, vm.ScanConcurrencyLoadSuspendPercent);
    }

    [Fact]
    public void ScanPerformance_ValuesRoundTripThroughEveryScanPage()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanPerformanceCategoryId);
        vm.SelectedScanConcurrencyModeIndex = 1;
        vm.ScanConcurrencyManualWorkers = 6;
        vm.ScanConcurrencyCpuSharePercent = 45;
        vm.ScanConcurrencyLoadShrinkPercent = 50;
        vm.ScanConcurrencyLoadSuspendPercent = 65;

        vm.SelectedSettingCategory = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanCategoryId);

        var options = vm.GetScanOptions();
        Assert.Equal("Manual", options.ScanConcurrencyMode);
        Assert.Equal(6, options.ScanConcurrencyManualWorkers);
        Assert.Equal(45, options.ScanConcurrencyCpuSharePercent);
        Assert.Equal(50, options.ScanConcurrencyLoadShrinkPercent);
        Assert.Equal(65, options.ScanConcurrencyLoadSuspendPercent);
    }

    [Fact]
    public void Search_HidesEveryScanSection()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanCategoryId);

        vm.SettingsSearchText = "zzzz-no-page";

        Assert.False(vm.ShowScanSection);
        Assert.False(vm.ShowScanExclusionsSection);
        Assert.False(vm.ShowScanRulesSection);
        Assert.False(vm.ShowScanCompletionSection);
        Assert.False(vm.ShowScanNewItemSection);
        Assert.False(vm.ShowScanPerformanceSection);
        Assert.False(vm.HasVisibleCategoryContent);
    }

    [Fact]
    public void Search_ForTheGroupName_KeepsOnlyTheExclusionPages()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.SettingsSearchText = LocalizationService.Current.Get(AppUiKeys.ScanExclusions);

        Assert.Equal(
            [
                OptionsDialogViewModel.ScanExclusionsCategoryId,
                OptionsDialogViewModel.ScanRulesCategoryId
            ],
            vm.FilteredSettingCategories.Select(category => category.Id));
        var header = Assert.Single(vm.SidebarEntries, entry => entry.IsGroupHeader);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.ScanExclusions), header.Title);
        Assert.DoesNotContain(vm.SidebarEntries, entry =>
            entry.Category?.Id == OptionsDialogViewModel.ScanCompletionCategoryId);
    }

    [Fact]
    public void Search_FindsTheCompletionPageByTitle()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.SettingsSearchText = "finishes";

        var completion = Assert.Single(vm.FilteredSettingCategories);
        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, completion.Id);
        var entry = Assert.Single(vm.SidebarEntries, item => !item.IsGroupHeader);
        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, entry.Category?.Id);
        Assert.Equal(OptionsDialogViewModel.ScanCompletionCategoryId, vm.SelectedSettingCategory?.Id);
    }

    [Fact]
    public void OptionsAndRules_RoundTripFromEveryScanPage()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetScanOptions(new ScanSettingsSnapshot(
            SkipSymbolicLinks: true,
            HiddenSystemFilePolicy: "Include",
            SkipRecycleBins: false,
            SkipWellKnownSystemFolders: false,
            SkipEmptyFolders: true,
            SkipOnlineOnlyCloudFiles: true,
            IncludeMetadata: true,
            ShowScanErrorsAfterScan: false,
            SaveScanErrorsToComments: true,
            EjectMediaAfterScan: true,
            ActivateMainWindowAfterScan: true,
            PlaySoundAfterScan: true));
        vm.SetScanExclusionRules(
        [
            new ScanExclusionRuleDocument { Pattern = "*.tmp", EntryType = "File", IsInclude = false }
        ]);

        foreach (var id in new[]
                 {
                     OptionsDialogViewModel.ScanCategoryId,
                     OptionsDialogViewModel.ScanExclusionsCategoryId,
                     OptionsDialogViewModel.ScanRulesCategoryId,
                     OptionsDialogViewModel.ScanCompletionCategoryId,
                     OptionsDialogViewModel.ScanNewItemCategoryId
                 })
        {
            vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == id);
            var options = vm.GetScanOptions();
            Assert.True(options.SkipSymbolicLinks);
            Assert.True(options.SaveScanErrorsToComments);
            Assert.True(options.EjectMediaAfterScan);
            Assert.True(options.ActivateMainWindowAfterScan);
            Assert.True(options.PlaySoundAfterScan);
            Assert.Equal("*.tmp", Assert.Single(vm.GetScanExclusionRules()).Pattern);
        }
    }

    [Fact]
    public async Task BlankRule_OnSave_RevealsTheRulesPage()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category =>
            category.Id == OptionsDialogViewModel.ScanCategoryId);
        vm.SettingsSearchText = LocalizationService.Current.Get(AppUiKeys.ScanSettings);
        vm.AddScanExclusionRuleCommand.Execute(null);
        vm.SelectedScanExclusionRule!.Pattern = "   ";

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.ShowScanAlert);
        Assert.Equal(OptionsDialogViewModel.ScanRulesCategoryId, vm.SelectedSettingCategory?.Id);
        Assert.True(vm.ShowScanRulesSection);
        Assert.False(vm.DialogAccepted);
    }
}

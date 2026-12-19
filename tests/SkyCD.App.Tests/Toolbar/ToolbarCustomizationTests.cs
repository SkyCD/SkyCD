using SkyCD.Presentation.Localization;
using System;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class ToolbarCustomizationTests
{
    [Fact]
    public void DefaultLayout_MatchesShippedToolbar()
    {
        var layout = ToolbarLayout.CreateDefault();

        Assert.Equal(
        [
            ToolbarCommandIds.NewCatalog,
            ToolbarCommandIds.OpenCatalog,
            ToolbarCommandIds.SaveCatalog,
            ToolbarItemDocument.SeparatorKind,
            ToolbarCommandIds.Find
        ], layout.Select(entry => entry.Kind == ToolbarItemDocument.SeparatorKind ? entry.Kind : entry.CommandId));
    }

    [Fact]
    public void Normalize_DropsUnknownAndDuplicateCommandsAndRepairsSeparators()
    {
        var layout = new[]
        {
            ToolbarItemDocument.Separator(),
            ToolbarItemDocument.Command(ToolbarCommandIds.Refresh),
            ToolbarItemDocument.Separator(),
            ToolbarItemDocument.Separator(),
            ToolbarItemDocument.Command(ToolbarCommandIds.Refresh),
            ToolbarItemDocument.Command("removed-command"),
            ToolbarItemDocument.Command(ToolbarCommandIds.Find),
            ToolbarItemDocument.Separator()
        };

        var normalized = ToolbarLayout.Normalize(layout, ToolbarCommandIds.All);

        Assert.Collection(normalized,
            entry => Assert.Equal(ToolbarCommandIds.Refresh, entry.CommandId),
            entry => Assert.Equal(ToolbarItemDocument.SeparatorKind, entry.Kind),
            entry => Assert.Equal(ToolbarCommandIds.Find, entry.CommandId));
    }

    [Fact]
    public void Normalize_AllStaleEntriesFallBackToDefault()
    {
        var normalized = ToolbarLayout.Normalize(
            [ToolbarItemDocument.Command("removed-command")], ToolbarCommandIds.All);

        Assert.Equal(
            ToolbarLayout.CreateDefault().Select(entry => entry.CommandId),
            normalized.Select(entry => entry.CommandId));
    }

    [Fact]
    public void Normalize_DeliberatelyEmptyLayoutStaysEmpty()
    {
        var normalized = ToolbarLayout.Normalize([], ToolbarCommandIds.All);

        Assert.Empty(normalized);
    }

    [Fact]
    public void Customization_TracksConfiguredLayoutAndResets()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var dialog = new ToolbarCustomizationViewModel(
            vm.ToolbarCommands(),
            [ToolbarItemDocument.Command(ToolbarCommandIds.NewCatalog)]);

        var refresh = dialog.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.Refresh);
        var find = dialog.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.Find);
        Assert.DoesNotContain(dialog.ConfiguredButtons, item => item.Id == ToolbarCommandIds.Refresh);

        dialog.ReplaceConfiguredButtons([.. dialog.ConfiguredButtons, refresh, find]);
        Assert.Equal(
            [ToolbarCommandIds.NewCatalog, ToolbarCommandIds.Refresh, ToolbarCommandIds.Find],
            dialog.GetLayout().Select(entry => entry.CommandId));

        dialog.ReplaceConfiguredButtons(
        [
            .. dialog.ConfiguredButtons,
            ToolbarConfiguratorItem.Separator(LocalizationService.Current.Get(AppUiKeys.Separator))
        ]);
        Assert.Equal(ToolbarItemDocument.SeparatorKind, dialog.GetLayout()[^1].Kind);

        var reordered = dialog.ConfiguredButtons.ToList();
        var moved = reordered[1];
        reordered.RemoveAt(1);
        reordered.Insert(0, moved);
        dialog.ReplaceConfiguredButtons(reordered);
        Assert.Equal(ToolbarCommandIds.Refresh, dialog.ConfiguredButtons[0].Id);

        dialog.ReplaceConfiguredButtons(dialog.ConfiguredButtons.Where(item => item.Id != ToolbarCommandIds.Refresh));
        Assert.DoesNotContain(dialog.ConfiguredButtons, item => item.Id == ToolbarCommandIds.Refresh);

        dialog.Reset();
        Assert.Equal(
            ToolbarLayout.CreateDefault().Select(entry => entry.CommandId),
            dialog.GetLayout().Select(entry => entry.CommandId));
    }

    [Fact]
    public void MainWindowViewModel_LoadToolbarLayoutNormalizesAndNotifies()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var raised = 0;
        vm.ToolbarItemsChanged += (_, _) => raised++;

        vm.LoadToolbarLayout([ToolbarItemDocument.Command("removed-command")]);

        Assert.Equal(1, raised);
        Assert.Equal(
            ToolbarLayout.CreateDefault().Select(entry => entry.CommandId),
            vm.ToolbarEntries.Select(entry => entry.CommandId));
    }

    [Fact]
    public void MainWindowViewModel_ApplyToolbarLayoutRaisesLayoutChangedForPersistence()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var applied = 0;
        var persisted = 0;
        vm.ToolbarItemsChanged += (_, _) => applied++;
        vm.ToolbarLayoutChanged += (_, _) => persisted++;

        vm.ApplyToolbarLayout([ToolbarItemDocument.Command(ToolbarCommandIds.Options)]);

        Assert.Equal(1, applied);
        Assert.Equal(1, persisted);
        Assert.Equal(ToolbarCommandIds.Options, Assert.Single(vm.ToolbarEntries).CommandId);
    }

    [Fact]
    public void ToolbarCommands_OfferEveryKnownCommandIdOnce()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        var commands = vm.ToolbarCommands();

        Assert.Equal(ToolbarCommandIds.All.Order(), commands.Select(command => command.Id).Order());
        Assert.All(commands, command => Assert.False(string.IsNullOrWhiteSpace(command.Label)));
        Assert.All(commands, command => Assert.False(string.IsNullOrWhiteSpace(command.Category)));
    }

    [Fact]
    public void ToolsMenu_DoesNotOfferCustomizeToolbarEntry()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var customizeLabel = LocalizationService.Current.Get(AppUiKeys.CustomizeToolbar);

        Assert.DoesNotContain(vm.ToolsMenuItems, item => item.Header == customizeLabel);
        Assert.False(vm.ToolsMenuItems[0].Header == "-");
        Assert.DoesNotContain(
            Enumerable.Range(1, vm.ToolsMenuItems.Count - 1),
            index => vm.ToolsMenuItems[index - 1].Header == "-" && vm.ToolsMenuItems[index].Header == "-");
    }

    [Fact]
    public void OptionsDialog_ShowsToolbarCategoryAndPage()
    {
        var options = new OptionsDialogViewModel(["English"]);
        var toolbarCategory = LocalizationService.Current.Get(AppUiKeys.Toolbar);

        Assert.Contains(options.SettingCategories, category => category.Title == toolbarCategory);
        Assert.False(options.ShowToolbarSection);

        options.SelectedSettingCategory = options.SettingCategories.Single(
            category => category.Title == toolbarCategory);

        Assert.True(options.IsToolbarCategorySelected);
        Assert.True(options.ShowToolbarSection);
        Assert.True(options.HasVisibleCategoryContent);
    }

    [Fact]
    public void OptionsDialog_SearchFindsToolbarCategory()
    {
        var options = new OptionsDialogViewModel(["English"]);
        var toolbarCategory = LocalizationService.Current.Get(AppUiKeys.Toolbar);

        options.SettingsSearchText = "toolbar";

        Assert.Contains(options.FilteredSettingCategories, category => category.Title == toolbarCategory);
        Assert.Equal(toolbarCategory, options.SelectedSettingCategory?.Title);
        Assert.True(options.ShowToolbarSection);

        options.SettingsSearchText = "customize";

        Assert.Contains(options.FilteredSettingCategories, category => category.Title == toolbarCategory);
    }

    [Fact]
    public void OptionsSave_AppliesEditedToolbarLayout()
    {
        using var main = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var options = new OptionsDialogViewModel(["English"]);
        options.SetToolbarCustomization(main.CreateToolbarCustomizationTargets(), main.ActiveToolbarId);
        options.ToolbarLayoutApplied += (_, args) => main.ApplyToolbarLayouts(args.Layouts);
        var toolbar = Assert.IsType<ToolbarCustomizationViewModel>(options.Toolbar);

        var refresh = toolbar.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.Refresh);
        toolbar.ReplaceConfiguredButtons([.. toolbar.ConfiguredButtons, refresh]);

        options.ConfirmCommand.Execute(null);

        Assert.True(options.DialogAccepted);
        Assert.Contains(main.ToolbarEntries, entry => entry.CommandId == ToolbarCommandIds.Refresh);
    }

    [Fact]
    public void OptionsCancel_LeavesToolbarLayoutUnchanged()
    {
        using var main = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var original = main.ToolbarEntries.Select(entry => entry.CommandId).ToArray();
        var options = new OptionsDialogViewModel(["English"]);
        options.SetToolbarCustomization(main.CreateToolbarCustomizationTargets(), main.ActiveToolbarId);
        options.ToolbarLayoutApplied += (_, args) => main.ApplyToolbarLayouts(args.Layouts);
        var toolbar = Assert.IsType<ToolbarCustomizationViewModel>(options.Toolbar);

        var refresh = toolbar.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.Refresh);
        toolbar.ReplaceConfiguredButtons([.. toolbar.ConfiguredButtons, refresh]);

        Assert.False(options.DialogAccepted);
        Assert.Equal(original, main.ToolbarEntries.Select(entry => entry.CommandId).ToArray());
    }

    [Fact]
    public void ToolbarCommands_UseLocalizedLabels()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        var find = vm.ToolbarCommands().Single(command => command.Id == ToolbarCommandIds.Find);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.Find), find.Label);
    }

    [Fact]
    public void ToolbarCommands_KeepMnemonicMarkersInDescriptorLabels()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        var newCatalog = vm.ToolbarCommands().Single(command => command.Id == ToolbarCommandIds.NewCatalog);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.New), newCatalog.Label);
        Assert.Contains("_", newCatalog.Label);
    }

    [Fact]
    public void CustomizationLists_StripMnemonicMarkersFromLabels()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var descriptor = vm.ToolbarCommands().Single(command => command.Id == ToolbarCommandIds.NewCatalog);
        var dialog = new ToolbarCustomizationViewModel(vm.ToolbarCommands(), ToolbarLayout.CreateDefault());

        var available = dialog.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.NewCatalog);
        var configured = dialog.ConfiguredButtons.Single(item => item.Id == ToolbarCommandIds.NewCatalog);

        Assert.Equal(MnemonicText.Strip(descriptor.Label), available.Label);
        Assert.Equal(MnemonicText.Strip(descriptor.Label), configured.Label);
        Assert.DoesNotContain("_", available.Label);
        Assert.DoesNotContain("_", configured.Label);
    }

    [Fact]
    public void CustomizationLists_StripBothMnemonicMarkers()
    {
        var descriptor = CreateDescriptor("&Save _As...");
        var dialog = new ToolbarCustomizationViewModel(
            [descriptor],
            [ToolbarItemDocument.Command("test-command")]);

        Assert.Equal("&Save _As...", descriptor.Label);
        Assert.Equal("Save As...", Assert.Single(dialog.AvailableButtons).Label);
        Assert.Equal("Save As...", Assert.Single(dialog.ConfiguredButtons).Label);
    }

    [Fact]
    public void CustomizationLists_KeepSeparatorLabelUnchanged()
    {
        var dialog = new ToolbarCustomizationViewModel(
            [CreateDescriptor("_New")],
            [ToolbarItemDocument.Separator()]);

        var separator = Assert.Single(dialog.ConfiguredButtons);

        Assert.True(separator.IsSeparator);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.Separator), separator.Label);
    }

    private static ToolbarCommandDescriptor CreateDescriptor(string label) => new()
    {
        Id = "test-command",
        Category = "File",
        Label = label,
        Command = new TestCommand()
    };

    private sealed class TestCommand : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
        }
    }
}

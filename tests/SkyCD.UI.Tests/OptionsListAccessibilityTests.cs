using SkyCD.Presentation.Localization;
using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsListAccessibilityTests
{
    [AvaloniaFact]
    public void ToolbarSelectorIdentifiesTheOnlyAvailableToolbar()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var target = new ToolbarCustomizationTarget("file", "File", new ToolbarCustomizationViewModel([], []));
        vm.SetToolbarCustomization([target], target.Id);
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var selector = window.FindControl<LabeledSelect>("ToolbarSelector")!;
            Assert.True(selector.IsEffectivelyVisible);
            Assert.Same(target, selector.SelectedValue);
            Assert.Equal(LocalizationService.Current.Get(AppUiKeys.Toolbar), ReadName(selector));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsRowsAndVisibilityCheckboxesIdentifyTheirColumns()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SetDetailsColumns(null);
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "details-columns");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var sidebar = FindRow(window, "SettingsCategoriesList", 0);
            Assert.Equal(vm.SidebarEntries[0].Title, ReadName(sidebar));

            var column = vm.DetailsColumns[0];
            var row = FindRow(window, "DetailsColumnsList", 0);
            Assert.Equal(column.Header, ReadName(row));
            Assert.Equal(column.Header, ReadName(Assert.Single(row.GetVisualDescendants().OfType<CheckBox>())));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToolbarRowsIdentifyCommandsAndSeparators()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [new ToolbarCommandDescriptor { Id = "search", Label = "Find", Category = "Catalog", Command = new RelayCommand(() => { }) }],
            [ToolbarItemDocument.Command("search"), ToolbarItemDocument.Separator()]);
        var main = new ToolbarCustomizationTarget("main", "Main", toolbar);
        var plugin = new ToolbarCustomizationTarget("plugin", "Plugin", new ToolbarCustomizationViewModel([], []));
        vm.SetToolbarCustomization([main, plugin], main.Id);
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Find", ReadName(FindRow(window, "ToolbarCommandsList", 0)));
            Assert.Equal("Find", ReadName(FindRow(window, "ToolbarLayoutList", 0)));
            Assert.True(toolbar.SelectedItems[1].IsSeparator);
            Assert.Equal(toolbar.SelectedItems[1].Label, ReadName(FindRow(window, "ToolbarLayoutList", 1)));

            var selector = window.FindControl<LabeledSelect>("ToolbarSelector")!;
            Assert.Equal(new[] { main, plugin }, selector.ItemsSource!.Cast<ToolbarCustomizationTarget>());
            selector.SelectedValue = plugin;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(plugin, vm.SelectedToolbarTarget);
            Assert.Empty(window.FindControl<ListBox>("ToolbarLayoutList")!.Items);

            selector.SelectedValue = main;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Find", ReadName(FindRow(window, "ToolbarLayoutList", 0)));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToolbarActionsExposeLocalizedNamesAndSupportKeyboardActivation()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [new ToolbarCommandDescriptor { Id = "search", Label = "Find", Category = "Catalog", Command = new RelayCommand(() => { }) }],
            []);
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var actions = new[]
            {
                (toolbar.AddCommand, AppUiKeys.AddToolbarButton, PackIconLucideKind.Plus),
                (toolbar.AddSeparatorCommand, AppUiKeys.AddSeparator, PackIconLucideKind.SeparatorVertical),
                (toolbar.MoveUpCommand, AppUiKeys.MoveUp, PackIconLucideKind.ArrowUp),
                (toolbar.MoveDownCommand, AppUiKeys.MoveDown, PackIconLucideKind.ArrowDown),
                (toolbar.ResetCommand, AppUiKeys.ResetToolbar, PackIconLucideKind.RotateCcw)
            };
            var buttons = window.GetVisualDescendants().OfType<Button>().ToList();
            foreach (var (command, key, icon) in actions)
            {
                var button = Assert.Single(buttons, candidate => candidate.Command == command);
                var label = LocalizationService.Current.Get(key);
                Assert.Equal(32, button.Bounds.Width);
                Assert.Equal(icon, Assert.IsType<PackIconControl>(button.Content).Kind);
                Assert.Equal(label, ReadName(button));
                Assert.Equal(label, ToolTip.GetTip(button));
                Assert.True(ToolTip.GetShowOnDisabled(button));
                Assert.Equal(command.CanExecute(null), button.IsEffectivelyEnabled);
            }

            var remove = Assert.Single(buttons, button => button.Command == toolbar.RemoveCommand);
            var removeLabel = LocalizationService.Current.Get(AppUiKeys.RemoveToolbarButton);
            Assert.Equal(32, remove.Bounds.Width);
            var removeIcon = Assert.IsType<Panel>(remove.Content);
            var removeDash = Assert.Single(removeIcon.Children.OfType<Rectangle>());
            Assert.True(removeDash.Bounds.Width > removeDash.Bounds.Height, "the remove icon should render as a flat dash");
            Assert.Equal(removeLabel, ReadName(remove));
            Assert.Equal(removeLabel, ToolTip.GetTip(remove));
            Assert.True(ToolTip.GetShowOnDisabled(remove));

            var add = Assert.Single(buttons, button => button.Command == toolbar.AddCommand);
            Assert.False(add.IsEffectivelyEnabled);
            Assert.False(remove.IsEffectivelyEnabled);
            toolbar.SelectedCommand = toolbar.AvailableCommands[0];
            Assert.True(add.IsEffectivelyEnabled);
            Assert.True(add.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Assert.Equal("Find", Assert.Single(toolbar.SelectedItems).Label);
            Dispatcher.UIThread.RunJobs();

            Assert.True(remove.IsEffectivelyEnabled);
            Assert.True(remove.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Assert.Empty(toolbar.SelectedItems);
        }
        finally
        {
            window.Close();
        }
    }

    private static ListBoxItem FindRow(Window window, string name, int index) =>
        Assert.IsType<ListBoxItem>(window.FindControl<ListBox>(name)!.ContainerFromIndex(index));

    private static string ReadName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();
}

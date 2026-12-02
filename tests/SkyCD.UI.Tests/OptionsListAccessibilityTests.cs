using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsListAccessibilityTests
{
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
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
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

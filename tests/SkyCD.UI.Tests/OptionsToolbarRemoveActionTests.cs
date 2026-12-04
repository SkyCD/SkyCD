using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsToolbarRemoveActionTests
{
    [AvaloniaFact]
    public void RemoveActionSitsCenteredBetweenTheTwoLists()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        var toolbar = new ToolbarCustomizationViewModel(
            [Command("open"), Command("save")],
            [ToolbarItemDocument.Command("open"), ToolbarItemDocument.Command("save")]);
        vm.SetToolbarCustomization([new ToolbarCustomizationTarget("main", "Main", toolbar)], "main");
        vm.SelectedTabIndex = vm.SettingCategories.ToList().FindIndex(category => category.Id == "toolbar");
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var lists = window.GetVisualDescendants().OfType<ListBox>().ToArray();
            var commandsList = Assert.Single(lists, list => ReferenceEquals(list.ItemsSource, toolbar.AvailableCommands));
            var toolbarList = Assert.Single(lists, list => ReferenceEquals(list.ItemsSource, toolbar.SelectedItems));

            var row = Assert.IsType<ListBoxItem>(toolbarList.ContainerFromIndex(0));
            Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(),
                button => ReferenceEquals(button.Command, toolbar.RemoveCommand));

            var remove = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                button => ReferenceEquals(button.Command, toolbar.RemoveCommand));
            var dash = Assert.Single(remove.GetVisualDescendants().OfType<Rectangle>());
            Assert.True(dash.Bounds.Width > dash.Bounds.Height, "remove icon should render as a flat dash");

            var dashTop = dash.TranslatePoint(default, remove)!.Value.Y;
            var dashCenter = dashTop + dash.Bounds.Height / 2;
            Assert.InRange(dashCenter, remove.Bounds.Height / 2 - 0.5, remove.Bounds.Height / 2 + 0.5);

            var commandsRight = commandsList.TranslatePoint(default, window)!.Value.X + commandsList.Bounds.Width;
            var toolbarLeft = toolbarList.TranslatePoint(default, window)!.Value.X;
            var removeCenterX = remove.TranslatePoint(default, window)!.Value.X + remove.Bounds.Width / 2;
            Assert.True(removeCenterX > commandsRight && removeCenterX < toolbarLeft,
                "the remove action should sit between the two lists");
            Assert.InRange(Math.Abs((removeCenterX - commandsRight) - (toolbarLeft - removeCenterX)), 0, 1);

            var listCenterY = commandsList.TranslatePoint(default, window)!.Value.Y + commandsList.Bounds.Height / 2;
            var removeCenterY = remove.TranslatePoint(default, window)!.Value.Y + remove.Bounds.Height / 2;
            Assert.True(removeCenterY < listCenterY, "the remove action is centered on the shared row, not on a list's content");

            var actions = remove.FindAncestorOfType<StackPanel>()!;
            var actionsRow = Assert.IsType<Grid>(actions.Parent);
            var actionsTop = actions.TranslatePoint(default, window)!.Value.Y;
            var actionsCenter = actionsTop + actions.Bounds.Height / 2;
            var rowTop = actionsRow.TranslatePoint(default, window)!.Value.Y;
            var rowCenter = rowTop + actionsRow.Bounds.Height / 2;
            Assert.InRange(actionsCenter, rowCenter - 0.5, rowCenter + 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    private static ToolbarCommandDescriptor Command(string id) =>
        new() { Id = id, Label = id, Category = "Catalog", Command = new RelayCommand(() => { }) };
}

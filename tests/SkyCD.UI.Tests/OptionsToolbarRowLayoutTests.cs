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

public sealed class OptionsToolbarRowLayoutTests
{
    [AvaloniaFact]
    public void RemoveButtonDashIsVerticallyCenteredInItsButton()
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
            var list = Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),
                candidate => ReferenceEquals(candidate.ItemsSource, toolbar.SelectedItems));
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var entry = toolbar.SelectedItems[0];
            var remove = Assert.Single(row.GetVisualDescendants().OfType<Button>(),
                candidate => ReferenceEquals(candidate.CommandParameter, entry));
            var dash = Assert.Single(remove.GetVisualDescendants().OfType<Rectangle>());

            Assert.True(dash.Bounds.Width > dash.Bounds.Height, "remove icon should render as a flat dash");

            var dashTop = dash.TranslatePoint(default, remove)!.Value.Y;
            var dashCenter = dashTop + dash.Bounds.Height / 2;
            var buttonCenter = remove.Bounds.Height / 2;
            Assert.InRange(dashCenter, buttonCenter - 0.5, buttonCenter + 0.5);

            var add = window.GetVisualDescendants().OfType<Button>()
                .First(button => ReferenceEquals(button.Command, vm.Toolbar!.AddCommand));
            Assert.InRange(Math.Abs(add.Bounds.Height - remove.Bounds.Height), 0, 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    private static ToolbarCommandDescriptor Command(string id) =>
        new() { Id = id, Label = id, Category = "Catalog", Command = new RelayCommand(() => { }) };
}

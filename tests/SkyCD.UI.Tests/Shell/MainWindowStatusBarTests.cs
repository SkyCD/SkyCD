using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.StatusBar;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class MainWindowStatusBarTests
{
    [AvaloniaFact]
    public void ToolbarAndNestedPluginMenuShowHintsInTheRenderedStatusBar()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var toolbarButton = new ClassicToolbarButton { Text = "_Open", Command = viewModel.OpenCatalogCommand };
        CommandStatusHint.SetEnabled(toolbarButton, true);
        var contextMenu = new ContextMenu
        {
            ItemsSource = new[]
            {
                new MainMenuItemViewModel
                {
                    Header = "Plugin",
                    Items =
                    [
                        new MainMenuItemViewModel
                        {
                            Header = "_Other action",
                            IsEnabled = false,
                            Description = "_Other action",
                            Command = new RelayCommand(() => { })
                        },
                        new MainMenuItemViewModel
                        {
                            Header = "_Look up metadata",
                            Description = "Find metadata for the selected item",
                            Command = new RelayCommand(() => { })
                        }
                    ]
                }
            }
        };
        var statusBar = new StatusBar();
        statusBar.Bind(StatusBar.StatusTextProperty, new Binding(nameof(MainWindowViewModel.DisplayStatusText)));
        var panel = new DockPanel { ContextMenu = contextMenu };
        DockPanel.SetDock(toolbarButton, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        panel.Children.Add(toolbarButton);
        panel.Children.Add(statusBar);
        panel.Children.Add(new Border());
        var window = new Window { Content = panel, DataContext = viewModel, Width = 320, Height = 200 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var statusText = statusBar.GetVisualDescendants().OfType<TextBlock>().First();
            var point = toolbarButton.TranslatePoint(new Point(5, 5), window);
            Assert.NotNull(point);
            window.MouseMove(point.Value, RawInputModifiers.None);
            Assert.Equal(viewModel.DescribeCommand(viewModel.OpenCatalogCommand, "Open"), statusText.Text);
            window.MouseMove(new Point(20, 150), RawInputModifiers.None);
            Assert.Equal(viewModel.StatusText, statusText.Text);

            contextMenu.Open(panel);
            Dispatcher.UIThread.RunJobs();
            var group = Assert.IsType<MenuItem>(contextMenu.ContainerFromIndex(0));
            Assert.True(group.Focus(NavigationMethod.Directional));
            Assert.Equal(LocalizationService.Current.Format("core.menu.commands.plugin_menu", "Plugin"), statusText.Text);
            group.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            var firstItem = Assert.IsType<MenuItem>(group.ContainerFromIndex(0));
            var popup = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(firstItem));
            var menuPoint = firstItem.TranslatePoint(new Point(5, 5), popup);
            Assert.NotNull(menuPoint);
            popup.MouseMove(menuPoint.Value, RawInputModifiers.None);
            Assert.Equal(LocalizationService.Current.Format("core.menu.commands.plugin_command", "Other action"), statusText.Text);

            var item = Assert.IsType<MenuItem>(group.ContainerFromIndex(1));
            Assert.True(item.Focus(NavigationMethod.Directional));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Find metadata for the selected item", statusText.Text);

            contextMenu.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(viewModel.StatusText, statusText.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void HoveringDisabledMainMenuItemShowsItsDescription()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var tools = new MenuItem
        {
            Header = "Tools",
            ItemsSource = viewModel.ToolsMenuItems,
            ItemContainerTheme = Assert.IsType<ControlTheme>(Application.Current!.FindResource("AppMenuItemTheme"))
        };
        var menu = new Menu();
        menu.Items.Add(tools);
        var window = new Window { Content = menu, DataContext = viewModel, Width = 320, Height = 200 };
        window.Show();
        try
        {
            tools.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            var index = Array.FindIndex(viewModel.ToolsMenuItems.ToArray(),
                item => item.BuiltInItem?.CommandId == "skycd.fill-missing-data");
            var missingData = Assert.IsType<MenuItem>(tools.ContainerFromIndex(index));
            Assert.False(missingData.IsEffectivelyEnabled);
            var popup = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(missingData));
            var point = missingData.TranslatePoint(new Point(5, 5), popup);
            Assert.NotNull(point);

            popup.MouseMove(point.Value, RawInputModifiers.None);
            Assert.Equal(LocalizationService.Current.Get("core.menu.commands.fill_missing_data"), viewModel.DisplayStatusText);

            tools.IsSubMenuOpen = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(viewModel.StatusText, viewModel.DisplayStatusText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "Sort items by file size", "Set the selected items’ status to “Reviewed”", "Clear status from the selected items")]
    [InlineData("lt", "Rikiuoti elementus pagal failų dydį", "Nustatyti pasirinktų elementų būseną „Reviewed“", "Pašalinti pasirinktų elementų būseną")]
    public void CatalogMenuHintsDescribeTheirActions(string language, string sortHint, string statusHint, string clearHint)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo(language));
        try
        {
            using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
            viewModel.SetStatusVariants([new StatusVariantDocument { Name = "Reviewed" }]);

            var toolbarMenu = viewModel.ViewMenuItems.Single(item => item.Key == "view_toolbars");
            Assert.NotEqual(toolbarMenu.Header, toolbarMenu.Description);
            Assert.All(toolbarMenu.Items, item =>
                Assert.Equal(localization.Format("core.menu.commands.toolbar_visibility", item.Header), item.Description));

            var bySize = viewModel.ViewMenuItems.SelectMany(item => item.Items)
                .Single(item => item.CommandParameter is DetailsColumnsCatalog.SizeId);
            Assert.Equal(sortHint, Describe(bySize));

            var statuses = viewModel.EditMenuItems.Single(item => item.Key == "edit_status");
            Assert.NotEqual(statuses.Header, statuses.Description);
            Assert.Collection(statuses.Items,
                item => Assert.Equal(clearHint, Describe(item)),
                item => Assert.Equal(statusHint, Describe(item)));

            Assert.Collection(viewModel.HelpMenuItems.Where(item => item.Command is not null),
                item => Assert.Equal(localization.Get("core.menu.commands.source_forge"), Describe(item)),
                item => Assert.Equal(localization.Get("core.menu.commands.git_hub"), Describe(item)),
                item => Assert.Equal(localization.Get("core.menu.commands.about"), Describe(item)));
            var missingData = viewModel.ToolsMenuItems.Single(item => item.BuiltInItem?.CommandId == "skycd.fill-missing-data");
            Assert.Equal(localization.Get("core.menu.commands.fill_missing_data"), Describe(missingData));

            string Describe(MainMenuItemViewModel item) =>
                viewModel.DescribeCommand(item.Command!, item.Header, item.Description, item.CommandParameter);
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void CommandHintsRestoreTheUnderlyingStatusAndIgnoreAnOlderExit()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var first = new object();
        var second = new object();
        viewModel.ShowTransientStatus("View mode: Details");

        viewModel.ShowCommandHint(first, "Open a catalog");
        Assert.Equal("Open a catalog", viewModel.DisplayStatusText);
        Assert.Equal("View mode: Details", viewModel.StatusText);

        viewModel.ShowCommandHint(second, "Save the catalog");
        viewModel.ClearCommandHint(first);
        Assert.Equal("Save the catalog", viewModel.DisplayStatusText);

        viewModel.ClearCommandHint(second);
        Assert.Equal("View mode: Details", viewModel.DisplayStatusText);
    }

    [AvaloniaFact]
    public void ProgressAndNewStatusTakePrecedenceOverCommandHints()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var owner = new object();
        viewModel.ShowCommandHint(owner, "Open a catalog");
        var previousStatus = viewModel.BeginCatalogLoad();
        viewModel.ReportCatalogLoadProgress(65);
        var progressStatus = viewModel.StatusText;

        viewModel.ShowCommandHint(owner, "Save the catalog");
        Assert.Equal(progressStatus, viewModel.DisplayStatusText);
        viewModel.EndCatalogLoad();
        viewModel.StatusText = previousStatus;
        Assert.Equal(previousStatus, viewModel.DisplayStatusText);

        viewModel.ShowCommandHint(owner, "Open a catalog");
        viewModel.StatusText = "The catalog is read-only.";
        Assert.Equal(viewModel.StatusText, viewModel.DisplayStatusText);
        viewModel.ClearCommandHint(owner);
        Assert.Equal("The catalog is read-only.", viewModel.DisplayStatusText);
    }

    [AvaloniaTheory]
    [InlineData("Details", "List")]
    [InlineData("Details", "Details")]
    public async Task LatestViewModeConfirmationGetsItsOwnTimeout(string firstMode, string latestMode)
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var defaultStatus = viewModel.StatusText;

        viewModel.SetViewModeCommand.Execute(firstMode);
        var firstStatus = viewModel.StatusText;
        Assert.NotEqual(defaultStatus, firstStatus);

        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        viewModel.SetViewModeCommand.Execute(latestMode);
        var latestStatus = viewModel.StatusText;
        Assert.NotEqual(defaultStatus, latestStatus);
        Assert.Equal(firstMode == latestMode, firstStatus == latestStatus);

        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(latestStatus, viewModel.StatusText);

        var owner = new object();
        viewModel.ShowCommandHint(owner, "Open a catalog");
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(defaultStatus, viewModel.StatusText);
        Assert.Equal("Open a catalog", viewModel.DisplayStatusText);
        viewModel.ClearCommandHint(owner);
        Assert.Equal(defaultStatus, viewModel.DisplayStatusText);
    }

    [AvaloniaFact]
    public async Task PendingConfirmationDoesNotClearLoadProgressOrAnError()
    {
        using var loading = MainWindowViewModel.CreateForInMemoryCatalog([]);
        using var failed = MainWindowViewModel.CreateForInMemoryCatalog([]);
        loading.SetViewModeCommand.Execute("Details");
        failed.SetViewModeCommand.Execute("Details");

        var previousStatus = loading.BeginCatalogLoad();
        loading.ReportCatalogLoadProgress(65);
        var progressStatus = loading.StatusText;
        Assert.NotEqual(previousStatus, progressStatus);
        loading.SetViewModeCommand.Execute("List");

        const string errorStatus = "The catalog is read-only.";
        failed.StatusText = errorStatus;

        await Task.Delay(TimeSpan.FromSeconds(4.5), TestContext.Current.CancellationToken);
        Assert.True(loading.IsProgressVisible);
        Assert.Equal(65, loading.ProgressValue);
        Assert.Equal(progressStatus, loading.StatusText);
        Assert.Equal(errorStatus, failed.StatusText);
    }
}

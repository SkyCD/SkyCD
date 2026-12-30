using NuGet.Versioning;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using SkyCD.App.Views;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Actions;
using SkyCD.UI.Dialogs;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// The plugin pages render one split control instead of the old state ComboBox: the primary part carries the
/// current state action and the dropdown carries Uninstall only when the catalog owns the installed files.
/// </summary>
public sealed class OptionsPluginActionLayoutTests
{
    private const string PluginId = "skycd.plugin.demo";

    [AvaloniaFact]
    public void InstalledPluginPane_ShowsSplitButtonWithUninstallDropdown()
    {
        using var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPluginUninstaller(new NeverCalledUninstaller());
        viewModel.SetPlugins([new OptionsPluginItem("Demo", "IFileFormatPluginCapability", "demo v1.0.0",
            id: PluginId, canBeUninstalled: true)]);
        Dispatcher.UIThread.RunJobs();

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var split = window.GetControl<PluginDetailsView>("InstalledPluginDetails")
                .GetControl<SplitActionButton>("PluginActionButton");
            var primary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PrimaryActionButton");
            var secondary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "SecondaryActionButton");

            Assert.True(primary.Bounds.Width > 0);
            Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginDisableAction),
                Assert.IsType<string>(primary.Content));
            Assert.True(secondary.IsVisible);

            // The dropdown opens a menu whose single entry is the uninstall action.
            secondary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var menu = Assert.IsType<MenuFlyout>(secondary.Flyout);
            var item = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
            Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginUninstallAction), item.Header);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UnavailablePlugin_ClickShowsOwnedRemovalDialogWithOk()
    {
        var folder = Path.Combine(Path.GetTempPath(), "skycd-plugin-demo");
        using var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPluginUninstaller(new NeverCalledUninstaller());
        viewModel.SetPlugins([new OptionsPluginItem("Demo", "IFileFormatPluginCapability", "demo v1.0.0",
            id: PluginId, canBeUninstalled: false, pluginFolder: folder) { IsAvailable = false }]);
        Dispatcher.UIThread.RunJobs();

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var split = window.GetControl<PluginDetailsView>("InstalledPluginDetails")
                .GetControl<SplitActionButton>("PluginActionButton");
            var secondary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "SecondaryActionButton");
            Assert.False(secondary.IsVisible);

            var details = window.GetControl<PluginDetailsView>("InstalledPluginDetails");
            var explanation = details.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Text == viewModel.PluginUninstallUnavailableMessage);
            var openFolder = details.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Command == viewModel.OpenSelectedPluginFolderCommand);
            Assert.False(explanation.IsEffectivelyVisible);
            Assert.True(openFolder.IsEffectivelyVisible);

            var primary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PrimaryActionButton");
            Assert.True(primary.IsEffectivelyEnabled);
            var point = primary.TranslatePoint(new Point(primary.Bounds.Width / 2, primary.Bounds.Height / 2), window);
            Assert.NotNull(point);
            window.MouseDown(point.Value, MouseButton.Left);
            window.MouseUp(point.Value, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            var dialog = Assert.IsType<QuestionDialog>(Assert.Single(window.OwnedWindows));
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == viewModel.PluginUninstallUnavailableMessage && text.Text.Contains(folder));
            var ok = Assert.Single(dialog.GetVisualDescendants().OfType<Button>());
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Ok), ok.Content);
            Assert.False(explanation.IsEffectivelyVisible);

            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.OwnedWindows);
            Assert.True(primary.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void InstalledPluginPrimaryButton_KeepsItsWidthAcrossLabels(string language)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo(language));

        using var viewModel = new OptionsDialogViewModel(["English"]);
        var available = new OptionsPluginItem("Available", "Capability", "1.0", id: "available", canBeUninstalled: true);
        var unavailable = new OptionsPluginItem("Unavailable", "Capability", "1.0", id: "unavailable") { IsAvailable = false };
        var incompatible = new OptionsPluginItem("Incompatible", "Capability", "1.0", id: "incompatible")
        {
            IsAvailable = false,
            IsHostIncompatible = true
        };
        viewModel.SetPlugins([available, unavailable, incompatible]);

        var window = new OptionsWindow { DataContext = viewModel, Width = 740, Height = 680 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var split = window.GetControl<PluginDetailsView>("InstalledPluginDetails")
                .GetControl<SplitActionButton>("PluginActionButton");
            var primary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PrimaryActionButton");

            viewModel.SelectedPlugin = available;
            Dispatcher.UIThread.RunJobs();
            var initialSize = primary.Bounds.Size;
            Assert.True(initialSize.Width > 0);
            Assert.Equal(localization.Get(TextKeys.PluginDisableAction), primary.Content);

            primary.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(localization.Get(TextKeys.PluginEnableAction), primary.Content);
            Assert.Equal(initialSize, primary.Bounds.Size);

            viewModel.SelectedPlugin = unavailable;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(localization.Get(TextKeys.PluginUnavailable), primary.Content);
            Assert.Equal(initialSize, primary.Bounds.Size);

            viewModel.SelectedPlugin = incompatible;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(localization.Get(TextKeys.PluginIncompatible), primary.Content);
            Assert.Equal(initialSize, primary.Bounds.Size);

            if (language == "en")
            {
                Assert.All(viewModel.PluginPrimaryActionSizingLabels, label => Assert.Matches(@"^[A-Za-z]+$", label));
            }
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void NotInstalledMarketplacePlugin_ShowsInstallWithoutDropdown()
    {
        using var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.IsMarketplaceBrowseSelected = true;
        viewModel.SelectedMarketplacePlugin = new MarketplacePluginItem(Package(PluginId, "1.0.0"));
        Dispatcher.UIThread.RunJobs();

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var split = window.GetControl<PluginDetailsView>("MarketplacePluginDetails")
                .GetControl<SplitActionButton>("PluginActionButton");
            var primary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PrimaryActionButton");
            var secondary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "SecondaryActionButton");

            Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginInstallAction),
                Assert.IsType<string>(primary.Content));
            Assert.True(primary.IsEnabled);
            Assert.False(secondary.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninstallFromDetails_RequiresConfirmationInEitherPane(bool marketplace)
    {
        using var viewModel = new OptionsDialogViewModel(["English"]);
        var uninstaller = new RecordingUninstaller();
        viewModel.SetPluginUninstaller(uninstaller);
        var installed = new OptionsPluginItem("Installed Demo", "Acme", "1.0", id: PluginId, canBeUninstalled: true);
        viewModel.SetPlugins([installed]);

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        try
        {
            viewModel.AnimatePluginRemovalAsync = null;
            if (marketplace)
            {
                viewModel.SelectedMarketplacePlugin = new MarketplacePluginItem(Package(PluginId, "2.0.0"), new()
                {
                    PluginId = PluginId,
                    PackageId = PluginId,
                    Status = PluginInstallOperationStatus.Installed,
                    ActiveVersion = "1.0.0"
                });
            }

            Dispatcher.UIThread.RunJobs();
            var pane = window.GetControl<PluginDetailsView>(
                marketplace ? "MarketplacePluginDetails" : "InstalledPluginDetails");
            Assert.True(pane.IsEffectivelyVisible);
            var split = pane.GetControl<SplitActionButton>("PluginActionButton");
            var secondary = split.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "SecondaryActionButton");
            Assert.True(secondary.IsEffectivelyVisible);
            secondary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<MenuFlyout>(secondary.Flyout);
            var uninstall = Assert.IsAssignableFrom<IAsyncRelayCommand>(Assert.IsType<MenuItem>(Assert.Single(menu.Items)).Command);
            menu.Hide();

            var canceled = uninstall.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<QuestionDialog>(Assert.Single(window.OwnedWindows));
            var name = marketplace ? "Demo" : installed.Name;
            Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallConfirmation, name),
                dialog.GetControl<TextBlock>("QuestionText").Text);
            Assert.Empty(uninstaller.Requests);
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            await canceled.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(uninstaller.Requests);
            Assert.Same(installed, Assert.Single(viewModel.Plugins));

            var confirmed = uninstall.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            dialog = Assert.IsType<QuestionDialog>(Assert.Single(window.OwnedWindows));
            var confirm = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, LocalizationService.Current.Get(TextKeys.PluginUninstallAction)));
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await confirmed.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(PluginId, Assert.Single(uninstaller.Requests));
            Assert.Empty(viewModel.Plugins);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class RecordingUninstaller : IPluginPackageUninstaller
    {
        public List<string> Requests { get; } = [];

        public Task<PluginInstallResult> UninstallAsync(string pluginId, CancellationToken cancellationToken = default)
        {
            Requests.Add(pluginId);
            return Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
        }
    }

    private static MarketplacePackage Package(string packageId, string version)
    {
        var sourceUri = new Uri("https://publisher.example/plugins.json");
        var release = new MarketplaceRelease
        {
            SourceUri = sourceUri,
            FeedUri = new Uri("https://feed.example/index.json"),
            PackageId = packageId,
            Version = PluginPackageVersion.Parse(version),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            Compatibility = PluginCompatibilityReport.Eligible()
        };
        return new MarketplacePackage
        {
            SourceUri = sourceUri,
            PackageId = packageId,
            DisplayName = "Demo",
            Publisher = "Acme Publishing",
            Summary = "Test package.",
            Releases = [release],
            BestRelease = release
        };
    }

    private sealed class NeverCalledUninstaller : IPluginPackageUninstaller
    {
        public Task<PluginInstallResult> UninstallAsync(
            string pluginId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Layout tests never uninstall.");
    }
}

using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.App.Views;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class PluginMarketplaceOptionsTests
{
    [AvaloniaFact]
    public void AdditionalInfoStatusDescribesTheStateRatherThanTheAction()
    {
        var package = Package("acme.one", "2.0.0");
        var item = new MarketplacePluginItem(package);
        Assert.Equal("Available", item.DetailStatusLabel);
        Assert.Equal("Install", item.PrimaryActionLabel);

        var installed = new MarketplacePluginItem(package, ActiveState(package.PackageId, "1.0.0"));
        Assert.Equal("Update available", installed.DetailStatusLabel);
        Assert.Equal("Update", installed.PrimaryActionLabel);

        item.ErrorMessage = "Test failure";
        Assert.Equal("Installation failed", item.DetailStatusLabel);
        Assert.Equal("Retry", item.PrimaryActionLabel);
    }

    [AvaloniaFact]
    public async Task ClickingPreselectedRowsSwitchesDetailsAndKeepsEachSelectedTab()
    {
        var package = Package("acme.one", "1.2.0") with { ProjectUrl = new Uri("https://publisher.example/one") };
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(package) };
        using var vm = CreateViewModel(service);
        var installed = new OptionsPluginItem("Installed demo", "Acme", "1.0", id: "acme.installed",
            description: "Installed description.", projectUrl: "https://publisher.example/installed");
        vm.SetPlugins([installed]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        await vm.ShowInstalledPluginsCommand.ExecuteAsync(null);
        vm.IsMarketplaceSectionExpanded = true;
        var item = Assert.Single(vm.FilteredMarketplacePlugins);
        Assert.Same(item, vm.SelectedMarketplacePlugin);
        var window = new OptionsWindow { DataContext = vm, Width = 780, Height = 620 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            await vm.ShowInstalledPluginsCommand.ExecuteAsync(null);
            var installedPane = window.GetControl<PluginDetailsView>("InstalledPluginDetails");
            var marketplacePane = window.GetControl<PluginDetailsView>("MarketplacePluginDetails");
            var installedTabs = installedPane.GetControl<TabControl>("PluginDetailTabs");
            var marketplaceTabs = marketplacePane.GetControl<TabControl>("PluginDetailTabs");

            Assert.Same(installed, vm.SelectedPlugin);
            Assert.True(installedPane.IsEffectivelyVisible);
            Assert.False(marketplacePane.IsEffectivelyVisible);
            Assert.Equal(installed.Name, installedPane.GetControl<TextBlock>("PluginDetailsTitle").Text);
            Assert.Equal(installed.Description, installedPane.GetControl<TextBlock>("PluginDescription").Text);
            installedTabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            AssertProjectLink(installedPane, installed.ProjectUrl, vm.OpenSelectedPluginProjectUrlCommand);

            ClickRow("MarketplacePluginsList", item.Title);
            Assert.True(marketplacePane.IsEffectivelyVisible);
            Assert.False(installedPane.IsEffectivelyVisible);
            Assert.Same(item, vm.SelectedMarketplacePlugin);
            Assert.Equal(item.Title, marketplacePane.GetControl<TextBlock>("PluginDetailsTitle").Text);
            Assert.Equal(item.Summary, marketplacePane.GetControl<TextBlock>("PluginDescription").Text);
            Assert.Equal(0, marketplaceTabs.SelectedIndex);
            marketplaceTabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            AssertProjectLink(marketplacePane, item.ProjectUrl, vm.OpenSelectedMarketplaceProjectUrlCommand);

            ClickRow("InstalledPluginsList", installed.Name);
            Assert.True(installedPane.IsEffectivelyVisible);
            Assert.False(marketplacePane.IsEffectivelyVisible);
            Assert.Equal(1, installedTabs.SelectedIndex);

            void ClickRow(string listName, string title)
            {
                var list = window.GetControl<ListBox>(listName);
                var label = Assert.Single(list.GetVisualDescendants().OfType<TextBlock>(),
                    candidate => candidate.IsEffectivelyVisible && candidate.Text == title);
                var point = label.TranslatePoint(new(label.Bounds.Width / 2, label.Bounds.Height / 2), window);
                Assert.NotNull(point);

                window.MouseDown(point.Value, MouseButton.Left);
                window.MouseUp(point.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertProjectLink(PluginDetailsView pane, string? url, ICommand command)
    {
        var link = pane.GetControl<Button>("PluginProjectLink");
        Assert.True(link.IsEffectivelyVisible);
        Assert.Same(command, link.Command);
        Assert.Equal(url, ToolTip.GetTip(link));
    }

    [AvaloniaFact]
    public async Task CachedRowsStayVisibleWithoutLoadingIndicatorDuringRefresh()
    {
        var refresh = new TaskCompletionSource<PluginCatalogSnapshot>();
        var service = new FakeMarketplaceService
        {
            CachedSnapshot = SnapshotAt(Package("acme.cached", "1.0.0")),
            PendingRefresh = refresh.Task
        };
        using var vm = CreateViewModel(service);
        var load = vm.LoadMarketplaceAsync(forceRefresh: false);
        vm.IsMarketplaceSectionExpanded = true;

        Assert.False(vm.IsMarketplaceLoading);
        Assert.True(vm.ShowMarketplacePaneList);
        Assert.Equal("acme.cached", Assert.Single(vm.FilteredMarketplacePlugins).PackageId);
        refresh.SetResult(SnapshotAt(Package("acme.refreshed", "2.0.0")));
        await load;
        Assert.Equal("acme.refreshed", Assert.Single(vm.FilteredMarketplacePlugins).PackageId);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Browse_KeepsRowTextReadable(bool dark)
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package("acme.one", "1.2.0")) };
        using var vm = CreateViewModel(service);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        vm.IsMarketplaceSectionExpanded = true;
        var item = Assert.Single(vm.FilteredMarketplacePlugins);
        var window = new OptionsWindow
        {
            DataContext = vm,
            RequestedThemeVariant = DetailsRowContrastTests.Theme(dark),
            Width = 780,
            Height = 620
        };
        window.Show();
        try
        {
            DetailsRowContrastTests.AssertInteractionContrast(window, item.Title, item.Publisher, item.VersionSummary);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Browse_ShowsArtworkOrGlyphInRowAndDetails(bool hasArtwork)
    {
        var package = Package("acme.one", "1.2.0") with
        {
            Icon = "Lucide:Archive",
            IconPng = hasArtwork ? Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==") : null
        };
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(package) };
        using var vm = CreateViewModel(service);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        vm.IsMarketplaceSectionExpanded = true;
        vm.SelectedMarketplacePlugin = Assert.Single(vm.FilteredMarketplacePlugins);
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        window.Width = 780;
        window.Height = 620;

        try
        {
            Dispatcher.UIThread.RunJobs();
            var artwork = window.GetVisualDescendants().OfType<ContentControl>()
                .Where(control => control.IsEffectivelyVisible).ToArray();
            foreach (var name in new[] { "MarketplaceRowIcon", "MarketplaceDetailsIcon" })
            {
                var slot = Assert.Single(artwork, candidate => candidate.Name == name);
                if (hasArtwork)
                {
                    var image = Assert.IsType<Image>(slot.Content);
                    Assert.NotNull(image.Source);
                    Assert.True(image.IsVisible);
                }
                else
                {
                    var glyph = Assert.IsType<PackIconControl>(slot.Content);
                    Assert.Equal(PackIconLucideKind.Archive, glyph.Kind);
                    Assert.True(glyph.IsVisible);
                    Assert.Equal(name == "MarketplaceRowIcon" ? 20d : 40d, glyph.Bounds.Width);
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Load_MapsCatalogStatesAndFiltersByText()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(
                Package("acme.one", "1.2.0"),
                Package("acme.two", "2.0.0"),
                Package("acme.three", "1.0.0", compatible: false),
                PackageWithoutRelease("acme.four"),
                Package("acme.five", "3.0.0"))
        };
        service.States["acme.two"] = ActiveState("acme.two", "1.0.0");
        service.States["acme.five"] = ActiveState("acme.five", "3.0.0");
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.True(vm.IsMarketplaceBrowseSelected);
        Assert.True(vm.ShowMarketplaceSection);
        Assert.False(vm.ShowInstalledPluginListSection);
        Assert.Equal(3, vm.FilteredMarketplacePlugins.Count);

        var one = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.one");
        Assert.Equal(MarketplacePluginItemState.Available, one.State);
        Assert.True(one.ShowPrimaryAction);

        vm.SelectedPlugin = new OptionsPluginItem("Two", "Acme", "1.0.0", id: "acme.two");
        var two = Assert.IsType<MarketplacePluginItem>(vm.SelectedInstalledMarketplacePackage);
        Assert.Equal(MarketplacePluginItemState.UpdateAvailable, two.State);
        Assert.Equal("2.0.0", two.AvailableVersion);
        Assert.Equal("1.0.0", two.ActiveVersion);

        var three = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.three");
        Assert.Equal(MarketplacePluginItemState.Incompatible, three.State);
        Assert.False(three.CanInstallOrUpdate);

        var four = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.four");
        Assert.Equal(MarketplacePluginItemState.Unavailable, four.State);

        Assert.DoesNotContain(vm.FilteredMarketplacePlugins, item => item.PackageId == "acme.five");

        vm.MarketplaceFilterText = "one";
        Assert.Single(vm.FilteredMarketplacePlugins);
        Assert.Equal("acme.one", vm.FilteredMarketplacePlugins[0].PackageId);
    }

    [AvaloniaFact]
    public async Task InstalledDetails_ShowsTheUpdateActionWithoutAMarketplaceRow()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package("acme.one", "2.0.0")) };
        service.States["acme.one"] = ActiveState("acme.one", "1.0.0");
        using var vm = CreateViewModel(service);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        var installed = new OptionsPluginItem("One", "Acme", "1.0.0", id: "acme.one");
        vm.Plugins.Add(installed);
        vm.FilteredPlugins.Add(installed);
        vm.SelectedPlugin = installed;
        await vm.ShowInstalledPluginsCommand.ExecuteAsync(null);

        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var update = window.GetControl<PluginDetailsView>("InstalledPluginDetails").GetControl<Button>("InstalledPluginUpdateButton");
            Assert.True(update.IsVisible);
            Assert.Same(vm.SelectedInstalledMarketplacePackage, update.CommandParameter);
            Assert.Empty(vm.FilteredMarketplacePlugins);
            Assert.False(vm.IsMarketplaceBrowseSelected);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Load_ShowsAnEmptyMarketplaceWhenEveryPackageIsCurrent()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.current", "1.0.0"))
        };
        service.States["acme.current"] = ActiveState("acme.current", "1.0.0");
        using var vm = CreateViewModel(service);
        vm.IsMarketplaceSectionExpanded = true;

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.Empty(vm.FilteredMarketplacePlugins);
        Assert.Null(vm.SelectedMarketplacePlugin);
        Assert.True(vm.ShowMarketplacePaneEmptyState);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
    }

    [AvaloniaFact]
    public async Task Load_DeduplicatesPackageIdsAcrossSources()
    {
        var first = Package("acme.shared", "1.0.0", source: "https://one.example/plugins.json");
        var second = Package("acme.shared", "1.4.0", source: "https://two.example/plugins.json");
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(first, second) };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        var item = Assert.Single(vm.FilteredMarketplacePlugins);
        Assert.Equal("1.4.0", item.AvailableVersion);
        Assert.Equal("two.example", item.Source);
    }

    [AvaloniaFact]
    public async Task Browse_LoadsOnceAndRefreshForcesAnotherLoad()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        Assert.Single(service.Loads);
        Assert.False(service.Loads[0].ForceRefresh);

        await vm.RefreshMarketplaceCommand.ExecuteAsync(null);
        Assert.Equal(2, service.Loads.Count);
        Assert.True(service.Loads[1].ForceRefresh);
    }

    [AvaloniaFact]
    public async Task CatalogFailure_ReportsStatusAndKeepsInstalledPluginsAvailable()
    {
        var service = new FakeMarketplaceService
        {
            LoadFailure = new InvalidOperationException("network down")
        };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.False(vm.IsMarketplaceLoading);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginCatalogFailure), vm.MarketplaceStatusMessage);
        Assert.True(vm.ShowMarketplaceStatusMessage);
        Assert.Empty(vm.FilteredMarketplacePlugins);
        Assert.True(vm.ShowMarketplaceEmptyState);

        vm.ShowInstalledPluginsCommand.Execute(null);
        Assert.True(vm.ShowInstalledPluginListSection);
        Assert.False(vm.ShowMarketplaceSection);
    }

    [AvaloniaFact]
    public async Task OfflineCatalog_ShowsOfflineMessageAndEmptyState()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = new PluginCatalogSnapshot
            {
                ResolvedAt = DateTimeOffset.UnixEpoch,
                CatalogStatus = PluginCatalogStatus.Offline,
                CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Offline)
            }
        };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginCatalogOffline), vm.MarketplaceStatusMessage);
        Assert.True(vm.ShowMarketplaceEmptyState);
    }

    [AvaloniaFact]
    public async Task PartialFailure_ReportsPartialMessageWithResults()
    {
        var package = Package("acme.one", "1.0.0");
        var failing = new PluginSourceSnapshot
        {
            ManifestUri = new Uri("https://down.example/plugins.json"),
            Status = PluginSourceStatus.Offline,
            Detail = PluginSourceStatusDetail.Create(PluginSourceStatus.Offline, 0)
        };
        var snapshot = SnapshotAt(package) with { Sources = [.. SnapshotAt(package).Sources, failing] };
        var service = new FakeMarketplaceService { Snapshot = snapshot };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginCatalogPartialFailure),
            vm.MarketplaceStatusMessage);
        Assert.Single(vm.FilteredMarketplacePlugins);
    }

    [AvaloniaFact]
    public async Task Request_WaitsForConfirmationAndDoesNotStageWhenCanceled()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        using var vm = CreateViewModel(service);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        var item = vm.FilteredMarketplacePlugins.Single();

        var confirmation = new TaskCompletionSource<bool>();
        vm.ConfirmMarketplaceInstallAsync = requestedItem =>
        {
            Assert.Same(item, requestedItem);
            Assert.Contains("Acme Publishing", requestedItem.Publisher);
            Assert.Contains("publisher.example", requestedItem.SourceLabel);
            return confirmation.Task;
        };

        var install = vm.RequestMarketplaceInstallCommand.ExecuteAsync(item);

        Assert.Same(item, vm.SelectedMarketplacePlugin);
        Assert.Empty(service.StagedReleases);

        confirmation.SetResult(false);
        await install;
        Assert.Empty(service.StagedReleases);
    }

    [AvaloniaFact]
    public async Task Confirm_StagesReleaseAndBlocksDuplicateRequestsUntilRestart()
    {
        var item = Package("acme.one", "1.0.0");
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(item) };
        service.StageResult = PluginInstallResult.Success(PendingState("acme.one", "1.0.0"));
        using var vm = CreateViewModel(service);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        var plugin = vm.FilteredMarketplacePlugins.Single();

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(plugin);

        Assert.Single(service.StagedReleases);
        Assert.Equal(item.BestRelease!.Version.Normalized, service.StagedReleases[0].Version.Normalized);
        Assert.Equal(MarketplacePluginItemState.RestartRequired, plugin.State);
        Assert.False(plugin.CanInstallOrUpdate);
        Assert.True(plugin.HasStatusMessage);
        Assert.Contains("restart", plugin.StatusMessage, StringComparison.OrdinalIgnoreCase);

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(plugin);
        Assert.Single(service.StagedReleases);
    }

    [AvaloniaFact]
    public async Task Failure_IsRetryableAndReportsCurrentVersionAvailability()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "2.0.0"))
        };
        service.States["acme.one"] = ActiveState("acme.one", "1.0.0");
        service.StageResult = PluginInstallResult.Failure(
            PluginInstallFailureReason.DownloadFailed,
            "download failed",
            FailedState("acme.one", "1.0.0", "2.0.0"));
        using var vm = CreateViewModel(service);
        vm.PluginInstallRetryCount = 0;
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        Assert.Empty(vm.FilteredMarketplacePlugins);
        vm.SelectedPlugin = new OptionsPluginItem("One", "Acme", "1.0.0", id: "acme.one");
        var plugin = Assert.IsType<MarketplacePluginItem>(vm.SelectedInstalledMarketplacePackage);

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(plugin);

        Assert.True(plugin.HasError);
        Assert.Contains("download failed", plugin.ErrorMessage);
        Assert.True(plugin.ShowRetryAction);
        Assert.Contains("1.0.0", plugin.StatusMessage);
        Assert.False(vm.IsMarketplaceBrowseSelected);
        Assert.Empty(vm.FilteredMarketplacePlugins);

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(plugin);
        Assert.Equal(2, service.StagedReleases.Count);
    }

    [AvaloniaFact]
    public async Task Switch_BackToInstalledKeepsCatalogSnapshot()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        using var vm = CreateViewModel(service);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        Assert.True(vm.ShowPluginViewSwitcher);

        vm.ShowInstalledPluginsCommand.Execute(null);

        Assert.False(vm.IsMarketplaceBrowseSelected);
        Assert.True(vm.ShowInstalledPluginListSection);
        Assert.False(vm.ShowMarketplaceSection);
        Assert.Empty(service.StagedReleases);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        Assert.Single(service.Loads);
        Assert.Single(vm.FilteredMarketplacePlugins);
    }

    [AvaloniaFact]
    public async Task OverviewEmptyState_FollowsTheSelectedPackageSummary()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(PackageWithoutRelease("acme.blank"), Package("acme.full", "1.0.0"))
        };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        var blank = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.blank");
        Assert.False(blank.HasSummary);
        vm.SelectedMarketplacePlugin = blank;
        Assert.True(vm.ShowMarketplacePluginSummaryEmptyState);

        var full = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.full");
        vm.SelectedMarketplacePlugin = full;
        Assert.False(vm.ShowMarketplacePluginSummaryEmptyState);
    }

    [AvaloniaFact]
    public async Task UninstallKeepsPluginListAtItsPreviousScrollOffset()
    {
        const string pluginId = "acme.installed";
        var packages = Enumerable.Range(0, 40).Select(i => Package($"acme.plugin{i:D2}", "1.0.0"));
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt([Package(pluginId, "1.0.0"), .. packages])
        };
        service.States[pluginId] = ActiveState(pluginId, "1.0.0");
        using var vm = CreateViewModel(service);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        vm.SetPlugins([new OptionsPluginItem("Installed", "Capability", "1.0", id: pluginId, canBeUninstalled: true)]);
        vm.SetPluginUninstaller(new SuccessfulUninstaller());
        vm.IsInstalledSectionExpanded = true;
        vm.IsMarketplaceSectionExpanded = true;
        await vm.LoadMarketplaceAsync(forceRefresh: false);

        var window = new OptionsWindow { DataContext = vm, Width = 780, Height = 620 };
        window.Show();
        try
        {
            vm.SelectedPlugin = Assert.Single(vm.FilteredPlugins);
            Dispatcher.UIThread.RunJobs();
            var scroll = window.FindControl<ListBox>("InstalledPluginsList")!
                .GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Avalonia.Vector(0, 500);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(500, scroll.Offset.Y);

            vm.ConfirmPluginUninstallAsync = _ => Task.FromResult(true);
            await vm.RequestPluginUninstallCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(vm.FilteredPlugins);
            Assert.Contains(vm.FilteredMarketplacePlugins, item => item.PackageId == pluginId);
            Assert.Equal(500, scroll.Offset.Y);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class SuccessfulUninstaller : IPluginPackageUninstaller
    {
        public Task<PluginInstallResult> UninstallAsync(string pluginId, CancellationToken cancellationToken) =>
            Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
    }

    private static OptionsDialogViewModel CreateViewModel(FakeMarketplaceService service)
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetPluginMarketplace(service);
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        return vm;
    }

    private static PluginCatalogSnapshot SnapshotAt(params MarketplacePackage[] packages)
    {
        var source = new PluginSourceSnapshot
        {
            ManifestUri = new Uri("https://publisher.example/plugins.json"),
            Status = PluginSourceStatus.Loaded,
            Detail = PluginSourceStatusDetail.Create(PluginSourceStatus.Loaded, 1),
            Publisher = "Acme Publishing",
            Packages = packages
        };
        return new PluginCatalogSnapshot
        {
            ResolvedAt = DateTimeOffset.UnixEpoch,
            CatalogStatus = PluginCatalogStatus.Loaded,
            CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Loaded),
            CatalogEndpoint = new Uri("https://catalog.example/plugins.json"),
            Sources = [source],
            Packages = packages
        };
    }

    private static MarketplacePackage Package(
        string packageId, string version, bool compatible = true, string source = "https://publisher.example/plugins.json")
    {
        var sourceUri = new Uri(source);
        var release = new MarketplaceRelease
        {
            SourceUri = sourceUri,
            FeedUri = new Uri("https://feed.example/index.json"),
            PackageId = packageId,
            Version = PluginPackageVersion.Parse(version),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            Compatibility = compatible
                ? PluginCompatibilityReport.Eligible()
                : PluginCompatibilityReport.HostTooOld(new NuGetVersion(9, 0, 0), new NuGetVersion(3, 0, 0))
        };
        return new MarketplacePackage
        {
            SourceUri = sourceUri,
            PackageId = packageId,
            DisplayName = packageId,
            Publisher = "Acme Publishing",
            Summary = "Test package.",
            Releases = [release],
            BestRelease = compatible ? release : null
        };
    }

    private static MarketplacePackage PackageWithoutRelease(string packageId) => new()
    {
        SourceUri = new Uri("https://publisher.example/plugins.json"),
        PackageId = packageId,
        DisplayName = packageId,
        Publisher = "Acme Publishing"
    };

    private static PluginInstallState ActiveState(string pluginId, string activeVersion) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.Installed,
        ActiveVersion = activeVersion
    };

    private static PluginInstallState PendingState(string pluginId, string version) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.PendingRestart,
        PendingVersion = version
    };

    private static PluginInstallState FailedState(string pluginId, string activeVersion, string failedVersion) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.Failed,
        ActiveVersion = activeVersion,
        PendingVersion = failedVersion,
        FailureReason = PluginInstallFailureReason.DownloadFailed,
        Error = "download failed"
    };

    private sealed class FakeMarketplaceService : IPluginMarketplaceService
    {
        public List<(bool ForceRefresh, PluginCatalogSnapshot Snapshot)> Loads { get; } = [];

        public PluginCatalogSnapshot Snapshot { get; set; } = new()
        {
            ResolvedAt = DateTimeOffset.UnixEpoch,
            CatalogStatus = PluginCatalogStatus.Loaded,
            CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Loaded)
        };

        public PluginCatalogSnapshot? CachedSnapshot { get; set; }
        public Task<PluginCatalogSnapshot>? PendingRefresh { get; set; }

        public Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, Action<PluginCatalogSnapshot?> showSnapshot,
            CancellationToken cancellationToken, CancellationToken networkCancellation)
        {
            cancellationToken.ThrowIfCancellationRequested();
            networkCancellation.ThrowIfCancellationRequested();
            showSnapshot(CachedSnapshot);
            return PendingRefresh ?? LoadAsync(forceRefresh, networkCancellation);
        }

        public Exception? LoadFailure { get; set; }

        public List<MarketplaceRelease> StagedReleases { get; } = [];

        public PluginInstallResult StageResult { get; set; } =
            PluginInstallResult.Success(PendingState("acme.one", "1.0.0"));

        public Dictionary<string, PluginInstallState> States { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, CancellationToken cancellationToken)
        {
            Loads.Add((forceRefresh, Snapshot));
            if (LoadFailure is not null)
            {
                throw LoadFailure;
            }

            return Task.FromResult(Snapshot);
        }

        public Task<PluginInstallResult> StageInstallAsync(MarketplaceRelease release, CancellationToken cancellationToken)
        {
            StagedReleases.Add(release);
            return Task.FromResult(StageResult);
        }

        public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates() => States;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>View-model surface of the JetBrains-style plug-ins page added for the redesigned Options pane.</summary>
public sealed class OptionsPluginsPageTests
{
    [Fact]
    public async Task MarketplaceOfflineStateStopsLoadingAndRestoresTheListOnReconnect()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package("acme.xml", "1.0.0")) };
        using var vm = CreateViewModel(service);
        vm.RestoreSettingCategory("plugins", 0);
        vm.SetPlugins([new OptionsPluginItem("Installed", "Test", "Test", true, "local")]);
        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);
        var item = Assert.Single(vm.FilteredMarketplacePlugins);
        Assert.True(vm.RequestMarketplaceInstallCommand.CanExecute(item));

        using var connection = new CancellationTokenSource();
        await vm.SetMarketplaceConnectionAsync(connection.Token);
        service.Load = async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return service.Snapshot;
        };
        var interrupted = vm.LoadMarketplaceAsync(forceRefresh: true);
        Assert.True(vm.IsMarketplaceLoading);

        connection.Cancel();
        await interrupted.WaitAsync(TimeSpan.FromSeconds(10));
        await vm.SetMarketplaceConnectionAsync(new CancellationToken(canceled: true));
        await vm.LoadMarketplaceAsync(forceRefresh: true);
        Assert.True(vm.IsMarketplaceOffline);
        Assert.False(vm.IsMarketplaceLoading);
        Assert.False(vm.ShowMarketplacePaneList);
        Assert.False(vm.RefreshMarketplaceCommand.CanExecute(null));
        Assert.False(vm.RequestMarketplaceInstallCommand.CanExecute(item));
        Assert.Single(vm.FilteredPlugins);
        Assert.Single(service.Loads);

        service.Load = null;
        using var recoveredConnection = new CancellationTokenSource();
        await vm.SetMarketplaceConnectionAsync(recoveredConnection.Token);
        Assert.False(vm.IsMarketplaceOffline);
        Assert.True(vm.ShowMarketplacePaneList);
        Assert.True(vm.RequestMarketplaceInstallCommand.CanExecute(item));
        Assert.Equal(2, service.Loads.Count);
        Assert.True(service.Loads[^1].ForceRefresh);
    }

    [Fact]
    public async Task PluginSearchText_FiltersInstalledAndMarketplaceLists()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(
                Package("acme.xml", "1.0.0", displayName: "XML"),
                Package("acme.json", "1.0.0", displayName: "JSON"))
        };
        using var vm = CreateViewModel(service);
        vm.SetPlugins(
        [
            new OptionsPluginItem("XML", "IFileFormatPluginCapability", "xml v2.0.0", id: "acme.xml"),
            new OptionsPluginItem("JSON", "IFileFormatPluginCapability", "json v2.0.0", id: "acme.json")
        ]);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        Assert.Equal(2, vm.FilteredMarketplacePlugins.Count);

        vm.PluginSearchText = "xml";

        Assert.Equal("xml", vm.PluginFilterText);
        Assert.Equal("xml", vm.MarketplaceFilterText);
        Assert.Equal(["XML"], vm.FilteredPlugins.Select(plugin => plugin.Name).ToArray());
        Assert.Equal("acme.xml", Assert.Single(vm.FilteredMarketplacePlugins).PackageId);
        Assert.Equal(1, vm.InstalledPluginsCount);
        Assert.Equal(1, vm.MarketplacePluginsCount);
        Assert.Contains("1", vm.InstalledPluginsHeader);
        Assert.Contains("1", vm.MarketplacePluginsHeader);

        vm.PluginSearchText = string.Empty;
        Assert.Equal(2, vm.FilteredPlugins.Count);
        Assert.Equal(2, vm.FilteredMarketplacePlugins.Count);
    }

    [Fact]
    public async Task MarketplaceRows_UseTheCatalogIconAndFallBackToTheNeutralGlyph()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(
                Package("acme.xml", "1.0.0", displayName: "XML", icon: "Lucide:Archive"),
                Package("acme.json", "1.0.0", displayName: "JSON", icon: "https://evil.example/icon.png"),
                Package("acme.csv", "1.0.0", displayName: "CSV"))
        };
        using var vm = CreateViewModel(service);

        await vm.LoadMarketplaceAsync(forceRefresh: false);

        var byId = vm.FilteredMarketplacePlugins.ToDictionary(item => item.PackageId);
        Assert.Equal("Lucide:Archive", byId["acme.xml"].IconKey);
        Assert.True(byId["acme.xml"].HasGlyphIcon);
        Assert.Equal("lucide:Puzzle", byId["acme.json"].IconKey);
        Assert.Equal("lucide:Puzzle", byId["acme.csv"].IconKey);
    }

    [Fact]
    public async Task EmptyCatalog_ShowsCatalogEmptyStateInsteadOfFilterMessage()
    {
        var service = new FakeMarketplaceService();
        using var vm = CreateViewModel(service);

        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);

        Assert.True(vm.ShowMarketplacePaneEmptyState);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
        Assert.False(vm.ShowMarketplacePaneList);
        Assert.False(vm.ShowMarketplaceStatusMessage);
        Assert.Equal(string.Empty, vm.MarketplaceStatusMessage);
    }

    [Fact]
    public async Task FilterWithNoMatches_ShowsEmptyStatesAndKeepsHeaderCounts()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.xml", "1.0.0", displayName: "XML"))
        };
        using var vm = CreateViewModel(service);
        vm.SetPlugins([new OptionsPluginItem("XML", "IFileFormatPluginCapability", "xml v2.0.0", id: "acme.xml")]);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);

        Assert.False(vm.ShowInstalledPluginsEmptyState);
        Assert.True(vm.ShowMarketplacePaneList);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
        Assert.False(vm.ShowMarketplacePaneEmptyState);

        vm.PluginSearchText = "no-such-plugin";

        Assert.True(vm.ShowInstalledPluginsEmptyState);
        Assert.False(vm.ShowMarketplacePaneList);
        Assert.True(vm.ShowMarketplacePaneFilterEmptyState);
        Assert.False(vm.ShowMarketplacePaneEmptyState);
        Assert.Empty(vm.FilteredPlugins);
        Assert.Empty(vm.FilteredMarketplacePlugins);
        Assert.Equal(0, vm.InstalledPluginsCount);
        Assert.Equal(0, vm.MarketplacePluginsCount);
        Assert.Contains("0", vm.InstalledPluginsHeader);
        Assert.Contains("0", vm.MarketplacePluginsHeader);
        Assert.False(vm.ShowMarketplaceStatusMessage);

        vm.PluginSearchText = string.Empty;

        Assert.False(vm.ShowInstalledPluginsEmptyState);
        Assert.True(vm.ShowMarketplacePaneList);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
    }

    [Fact]
    public async Task InstalledList_WhileScanning_HoldsItsCountOpenAndHidesTheNoMatchState()
    {
        using var vm = CreateViewModel(new FakeMarketplaceService());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SetPluginPathScanner(async (_, _) =>
        {
            await release.Task;
            vm.SetPlugins([new OptionsPluginItem("Sample", "Author", "sample v1.0")]);
        });
        var raised = new List<string>();
        vm.PropertyChanged += (_, args) => raised.Add(args.PropertyName ?? string.Empty);

        var scan = vm.ReloadPluginsAsync();

        Assert.True(vm.IsPluginPathScanning);
        Assert.False(vm.ShowInstalledPluginsEmptyState);
        Assert.False(vm.ShowInstalledPluginSection);
        Assert.False(vm.ShowMarketplacePluginSection);
        Assert.Contains("…", vm.InstalledPluginsHeader);
        Assert.DoesNotContain("0", vm.InstalledPluginsHeader);

        release.SetResult();
        await scan;

        Assert.False(vm.IsPluginPathScanning);
        Assert.True(vm.ShowInstalledPluginSection);
        Assert.True(vm.ShowMarketplacePluginSection);
        Assert.Contains("1", vm.InstalledPluginsHeader);
        Assert.DoesNotContain("…", vm.InstalledPluginsHeader);
        Assert.Contains(nameof(vm.InstalledPluginsHeader), raised);
        Assert.Contains(nameof(vm.ShowInstalledPluginsEmptyState), raised);
        Assert.Contains(nameof(vm.ShowInstalledPluginSection), raised);
        Assert.Contains(nameof(vm.ShowMarketplacePluginSection), raised);
    }

    [Fact]
    public async Task InstalledList_AFailedScanReportsTheFailureInsteadOfTheFilterMismatch()
    {
        using var vm = CreateViewModel(new FakeMarketplaceService());
        vm.SetPluginPathScanner((_, _) => Task.FromException(new InvalidOperationException("unreadable folder")));

        await vm.ReloadPluginsAsync();

        Assert.True(vm.PluginScanFailed);
        Assert.False(vm.ShowInstalledPluginsEmptyState);
        Assert.Equal(0, vm.InstalledPluginsCount);
        Assert.Contains("0", vm.InstalledPluginsHeader);
    }

    [Fact]
    public async Task MarketplaceHeader_HoldsItsCountOpenUntilTheCatalogArrives()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package("acme.xml", "1.0.0")) };
        var pending = new TaskCompletionSource<PluginCatalogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Load = _ => pending.Task;
        using var vm = CreateViewModel(service);
        vm.IsMarketplaceSectionExpanded = true;

        var load = vm.LoadMarketplaceAsync(forceRefresh: false);

        Assert.True(vm.IsMarketplaceLoading);
        Assert.Contains("…", vm.MarketplacePluginsHeader);
        Assert.False(vm.ShowMarketplacePaneEmptyState);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
        Assert.False(vm.ShowMarketplacePaneList);

        pending.SetResult(service.Snapshot);
        await load;

        Assert.False(vm.IsMarketplaceLoading);
        Assert.Contains("1", vm.MarketplacePluginsHeader);
        Assert.True(vm.ShowMarketplacePaneList);
    }

    [Fact]
    public async Task ClosingOptionsWhileCatalogLoads_DoesNotShowAFailure()
    {
        var pendingLoad = new TaskCompletionSource<PluginCatalogSnapshot>();
        CancellationToken loadToken = default;
        var service = new FakeMarketplaceService
        {
            Load = token =>
            {
                loadToken = token;
                return pendingLoad.Task;
            }
        };
        var vm = CreateViewModel(service);
        var load = vm.LoadMarketplaceAsync(forceRefresh: false);

        vm.Dispose();
        pendingLoad.SetCanceled(loadToken);
        await load;

        Assert.True(loadToken.IsCancellationRequested);
        Assert.False(vm.IsMarketplaceLoading);
        Assert.False(vm.ShowMarketplaceStatusMessage);
    }

    [Fact]
    public async Task CatalogFailure_ShowsOnlyTheFailureStatusWithoutEmptyStateMessages()
    {
        var service = new FakeMarketplaceService { LoadFailure = new InvalidOperationException("network down") };
        using var vm = CreateViewModel(service);

        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);

        Assert.True(vm.ShowMarketplaceStatusMessage);
        Assert.False(vm.ShowMarketplacePaneEmptyState);
        Assert.False(vm.ShowMarketplacePaneFilterEmptyState);
        Assert.False(vm.ShowMarketplacePaneList);
    }

    [Fact]
    public async Task MarketplaceSection_LoadsCountWhileCollapsed_AndReusesCatalogWhenToggled()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        using var vm = CreateViewModel(service);

        Assert.False(vm.IsMarketplaceSectionExpanded);
        Assert.False(vm.ShowMarketplaceSectionContent);
        Assert.Empty(service.Loads);

        vm.RestoreSettingCategory("plugins", legacyTabIndex: 0);

        Assert.Contains("1", vm.MarketplacePluginsHeader);
        Assert.False(vm.ShowMarketplaceSectionContent);
        Assert.False(vm.ShowMarketplacePaneList);

        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);

        Assert.True(vm.IsMarketplaceSectionExpanded);
        Assert.True(vm.ShowMarketplaceSectionContent);
        Assert.False(vm.ShowMarketplacePaneEmptyState);
        var load = Assert.Single(service.Loads);
        Assert.False(load.ForceRefresh);

        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);
        Assert.False(vm.IsMarketplaceSectionExpanded);
        await vm.ToggleMarketplaceSectionCommand.ExecuteAsync(null);
        Assert.True(vm.IsMarketplaceSectionExpanded);
        Assert.Single(service.Loads);
    }

    [Fact]
    public async Task UpdateAllCommand_RequiresAnAvailableUpdate_AndForcesRefresh()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        // Staged for the next restart: no further install or update may be offered until the host restarts.
        service.States["acme.one"] = PendingState("acme.one", "1.0.0");
        using var vm = CreateViewModel(service);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        Assert.False(vm.HasAvailableMarketplaceUpdates);
        // The installed rescan the dialog runs on Save is not observable here, so the gated action is the contract.
        Assert.False(CanUpdateAllPlugins(vm));

        service.Snapshot = SnapshotAt(Package("acme.one", "2.0.0"));
        service.States["acme.one"] = ActiveState("acme.one", "1.0.0");
        vm.SetPlugins([new OptionsPluginItem("One", "Acme", "1.0.0", id: "acme.one")]);
        await vm.RefreshMarketplaceCommand.ExecuteAsync(null);

        Assert.Equal(2, service.Loads.Count);
        Assert.True(service.Loads[^1].ForceRefresh);
        Assert.Empty(vm.FilteredMarketplacePlugins);
        Assert.True(vm.SelectedInstalledMarketplacePackage!.UpdateAvailable);
        Assert.True(vm.HasAvailableMarketplaceUpdates);
        Assert.True(CanUpdateAllPlugins(vm));

        var refreshed = false;
        vm.RefreshPluginsRequested += (_, _) => refreshed = true;
        await vm.UpdateAllPluginsCommand.ExecuteAsync(null);

        Assert.True(refreshed);
        Assert.Equal(3, service.Loads.Count);
        Assert.True(service.Loads[^1].ForceRefresh);
    }

    [Fact]
    public async Task Refresh_PreservesSelectionByPackageIdAmongVisibleResults()
    {
        var first = Package("acme.first", "1.0.0", "Catalog First");
        var second = Package("acme.second", "1.0.0", "Catalog Second");
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(first, second) };
        using var vm = CreateViewModel(service);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        vm.MarketplaceFilterText = "Catalog";
        var previous = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == second.PackageId);
        vm.SelectedMarketplacePlugin = previous;

        var updated = Package("ACME.SECOND", "2.0.0", "Catalog Second");
        service.Snapshot = SnapshotAt(first, updated);
        await vm.RefreshMarketplaceCommand.ExecuteAsync(null);

        var selected = Assert.IsType<MarketplacePluginItem>(vm.SelectedMarketplacePlugin);
        Assert.Same(vm.FilteredMarketplacePlugins.Single(item => item.PackageId == updated.PackageId), selected);
        Assert.NotSame(previous, selected);
        Assert.Equal("2.0.0", selected.AvailableVersion);

        service.Snapshot = SnapshotAt(first, updated with { DisplayName = "Renamed Second" });
        await vm.RefreshMarketplaceCommand.ExecuteAsync(null);

        Assert.Same(Assert.Single(vm.FilteredMarketplacePlugins), vm.SelectedMarketplacePlugin);
        Assert.Equal(first.PackageId, vm.SelectedMarketplacePlugin?.PackageId);
    }

    [Fact]
    public async Task SelectingItems_SwitchesTheDetailPane()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.first", "1.0.0"), Package("acme.second", "1.0.0"))
        };
        using var vm = CreateViewModel(service);
        var installed = new OptionsPluginItem("XML", "IFileFormatPluginCapability", "xml v2.0.0", id: "acme.xml");
        vm.SetPlugins([installed]);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        // Loading in the background selects a catalog item without taking over the detail pane.
        Assert.False(vm.IsMarketplaceBrowseSelected);
        Assert.NotNull(vm.SelectedMarketplacePlugin);

        vm.ShowInstalledPluginsCommand.Execute(null);
        Assert.False(vm.IsMarketplaceBrowseSelected);
        Assert.Same(installed, vm.SelectedPlugin);
        Assert.Equal("xml v2.0.0", vm.SelectedPluginDetailsVersion);
        Assert.Equal("acme.xml", vm.SelectedPluginDetailsId);
        Assert.Equal("IFileFormatPluginCapability", vm.SelectedPluginDetailsType);
        Assert.Equal(string.Empty, vm.SelectedPluginDetailsExtension);
        Assert.False(vm.HasSelectedPluginDetailsExtension);

        vm.SelectedMarketplacePlugin = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.second");
        Assert.True(vm.IsMarketplaceBrowseSelected);
        Assert.Same(vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.second"), vm.SelectedMarketplacePlugin);
    }

    /// <summary>
    /// Regression guard for the pre-existing marketplace Browse view: the plug-ins page additions must not change
    /// the "installed vs. catalog" switch, the load-once behavior or the empty-state reporting.
    /// </summary>
    [Fact]
    public async Task MarketplaceBrowse_KeepsItsFirstLoadAndSectionSwitch()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"))
        };
        using var vm = CreateViewModel(service);

        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);
        await vm.ShowMarketplacePluginsCommand.ExecuteAsync(null);

        Assert.True(vm.ShowMarketplaceSection);
        Assert.False(vm.ShowInstalledPluginListSection);
        Assert.True(vm.ShowPluginViewSwitcher);
        var load = Assert.Single(service.Loads);
        Assert.False(load.ForceRefresh);

        vm.ShowInstalledPluginsCommand.Execute(null);
        Assert.False(vm.IsMarketplaceBrowseSelected);
        Assert.True(vm.ShowInstalledPluginListSection);
        Assert.False(vm.ShowMarketplaceSection);
    }

    [Fact]
    public async Task MarketplaceInstall_QueuesAnotherRowUntilFirstInstallAndRefreshFinish()
    {
        var firstResult = new TaskCompletionSource<PluginInstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"), Package("acme.two", "1.0.0")),
            Install = release => release.PackageId == "acme.one"
                ? firstResult.Task
                : Task.FromResult(PluginInstallResult.Success(ActiveState(release.PackageId, "1.0.0")))
        };
        using var vm = CreateViewModel(service);
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshCount = 0;
        vm.RefreshAfterMarketplaceInstallAsync = _ =>
        {
            if (++refreshCount != 1)
            {
                return Task.CompletedTask;
            }

            refreshStarted.SetResult();
            return firstRefresh.Task;
        };
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var first = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.one");
        var second = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.two");

        var firstInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(first);
        Assert.True(first.IsBusy);
        Assert.True(vm.RequestMarketplaceInstallCommand.CanExecute(second));
        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(first);
        var secondInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(second);

        Assert.Single(service.StagedReleases);
        Assert.True(second.IsBusy);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginInstallQueued), second.StatusLabel);
        Assert.Same(second, Assert.Single(vm.QueuedMarketplaceInstalls));
        Assert.True(vm.HasQueuedMarketplaceInstalls);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginInstallQueueSummary, 1),
            vm.QueuedMarketplaceInstallsSummary);
        await vm.LoadMarketplaceAsync(forceRefresh: true);
        Assert.Contains(first, vm.FilteredMarketplacePlugins);
        Assert.Contains(second, vm.FilteredMarketplacePlugins);

        firstResult.SetResult(PluginInstallResult.Success(ActiveState(first.PackageId, "1.0.0")));
        await refreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(service.StagedReleases);
        firstRefresh.SetResult();
        await Task.WhenAll(firstInstall, secondInstall);
        Assert.False(first.IsBusy);
        Assert.True(first.IsInstalled);
        Assert.True(second.IsInstalled);
        Assert.Equal([first.PackageId, second.PackageId], service.StagedReleases.Select(release => release.PackageId));
        Assert.Equal(2, refreshCount);
        Assert.Empty(vm.QueuedMarketplaceInstalls);
        Assert.False(vm.HasQueuedMarketplaceInstalls);
    }

    [Fact]
    public async Task MarketplaceInstall_RecoversDuringAutomaticRetry()
    {
        var attempts = 0;
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0")),
            Install = release => Task.FromResult(++attempts == 1
                ? FailedInstall(release.PackageId)
                : PluginInstallResult.Success(ActiveState(release.PackageId, "1.0.0")))
        };
        using var vm = CreateViewModel(service);
        Assert.Equal(5, vm.PluginInstallRetryCount);
        Assert.Equal(5, new AppOptionsDocument().PluginInstallRetryCount);
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var item = Assert.Single(vm.FilteredMarketplacePlugins);

        var install = vm.RequestMarketplaceInstallCommand.ExecuteAsync(item);

        Assert.True(item.IsBusy);
        Assert.False(item.ShowRetryAction);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginInstallRetryWaiting, 1, 5), item.StatusLabel);
        await install;
        Assert.Equal(2, attempts);
        Assert.True(item.IsInstalled);
        Assert.False(item.HasError);
    }

    [Fact]
    public async Task MarketplaceInstall_ReportsPostInstallRefreshFailureAsAListError()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0")),
            Install = release => Task.FromResult(PluginInstallResult.Success(ActiveState(release.PackageId, "1.0.0")))
        };
        using var vm = CreateViewModel(service);
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        vm.RefreshAfterMarketplaceInstallAsync = _ => Task.FromException(new InvalidOperationException("refresh failed"));
        var failures = new List<string>();
        vm.MarketplaceInstallFailed += (_, message) => failures.Add(message);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var item = Assert.Single(vm.FilteredMarketplacePlugins);

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(item);

        Assert.True(item.IsInstalled);
        Assert.True(vm.PluginScanFailed);
        Assert.Empty(failures);
        Assert.Single(service.StagedReleases);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task MarketplaceInstall_OffersManualRetryAfterConfiguredAttempts(int retryCount)
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0")),
            Install = release => Task.FromResult(FailedInstall(release.PackageId))
        };
        using var vm = CreateViewModel(service);
        var failures = new List<string>();
        vm.MarketplaceInstallFailed += (_, message) => failures.Add(message);
        vm.PluginInstallRetryCount = retryCount;
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var item = Assert.Single(vm.FilteredMarketplacePlugins);

        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(item);

        Assert.Equal(1 + retryCount, service.StagedReleases.Count);
        Assert.Equal("download failed", Assert.Single(failures));
        Assert.False(item.IsBusy);
        Assert.True(item.ShowRetryAction);
        Assert.Equal("download failed", item.ErrorMessage);

        service.Install = release =>
            Task.FromResult(PluginInstallResult.Success(ActiveState(release.PackageId, "1.0.0")));
        await vm.RequestMarketplaceInstallCommand.ExecuteAsync(item);
        Assert.Single(failures);
        Assert.True(item.IsInstalled);
        Assert.False(item.ShowRetryAction);
    }

    [Fact]
    public async Task MarketplaceInstall_FailureContinuesWithTheNextQueuedPlugin()
    {
        var firstAttempt = new TaskCompletionSource<PluginInstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondResult = new TaskCompletionSource<PluginInstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstAttempts = 0;
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"), Package("acme.two", "1.0.0")),
            Install = release =>
            {
                if (release.PackageId == "acme.two")
                {
                    secondStarted.SetResult();
                    return secondResult.Task;
                }

                return Interlocked.Increment(ref firstAttempts) == 1
                    ? firstAttempt.Task
                    : Task.FromResult(FailedInstall(release.PackageId));
            }
        };
        using var vm = CreateViewModel(service);
        vm.PluginInstallRetryCount = 1;
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var first = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.one");
        var second = vm.FilteredMarketplacePlugins.Single(item => item.PackageId == "acme.two");

        var firstInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(first);
        var secondInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(second);
        firstAttempt.SetResult(FailedInstall("acme.one"));
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The failed plugin's retry waits behind the plugin that is already installing.
        await Task.Delay(400);
        Assert.Equal(["acme.one", "acme.two"], service.StagedReleases.Select(release => release.PackageId));
        Assert.False(firstInstall.IsCompleted);

        secondResult.SetResult(PluginInstallResult.Success(ActiveState("acme.two", "1.0.0")));
        await secondInstall.WaitAsync(TimeSpan.FromSeconds(5));
        await firstInstall.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(second.IsInstalled);
        Assert.False(second.HasError);
        Assert.True(first.ShowRetryAction);
        Assert.False(first.IsBusy);
        Assert.Equal("download failed", first.ErrorMessage);
        Assert.Equal(["acme.one", "acme.two", "acme.one"],
            service.StagedReleases.Select(release => release.PackageId));
        Assert.Empty(vm.QueuedMarketplaceInstalls);
    }

    [Fact]
    public async Task MarketplaceInstall_DisposingOptionsCancelsDelayAndQueuedInstall()
    {
        var service = new FakeMarketplaceService
        {
            Snapshot = SnapshotAt(Package("acme.one", "1.0.0"), Package("acme.two", "1.0.0")),
            Install = release => Task.FromResult(FailedInstall(release.PackageId))
        };
        using var vm = CreateViewModel(service);
        vm.ConfirmMarketplaceInstallAsync = _ => Task.FromResult(true);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        var first = vm.FilteredMarketplacePlugins[0];
        var second = vm.FilteredMarketplacePlugins[1];

        var firstInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(first);
        var secondInstall = vm.RequestMarketplaceInstallCommand.ExecuteAsync(second);
        vm.Dispose();
        await Task.WhenAll(firstInstall, secondInstall);

        Assert.Single(service.StagedReleases);
        Assert.Empty(vm.QueuedMarketplaceInstalls);
        Assert.All(new[] { first, second }, item =>
        {
            Assert.False(item.IsBusy);
            Assert.False(item.ShowRetryAction);
            Assert.False(item.HasStatusMessage);
        });
    }

    private static PluginInstallResult FailedInstall(string packageId) =>
        PluginInstallResult.Failure(PluginInstallFailureReason.DownloadFailed, "download failed",
            PluginInstallState.NotInstalled(packageId));

    /// <summary>Evaluates the private update-all guard; the cached async-command CanExecute state is not polled here.</summary>
    private static bool CanUpdateAllPlugins(OptionsDialogViewModel vm) =>
        (bool)typeof(OptionsDialogViewModel)
            .GetMethod("CanUpdateAllPlugins", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(vm, [])!;

    private static OptionsDialogViewModel CreateViewModel(FakeMarketplaceService service)
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetPluginMarketplace(service);
        return vm;
    }

    private static PluginCatalogSnapshot SnapshotAt(params MarketplacePackage[] packages)
    {
        var source = new PluginSourceSnapshot
        {
            ManifestUri = new Uri("https://publisher.example/plugins.json"),
            Status = PluginSourceStatus.Loaded,
            Detail = PluginSourceStatusDetail.Create(PluginSourceStatus.Loaded, packages.Length),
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
        string packageId,
        string version,
        string? displayName = null,
        string source = "https://publisher.example/plugins.json",
        string? icon = null)
    {
        var sourceUri = new Uri(source);
        var release = new MarketplaceRelease
        {
            SourceUri = sourceUri,
            FeedUri = new Uri("https://feed.example/index.json"),
            PackageId = packageId,
            Version = PluginPackageVersion.Parse(version),
            MinHostVersion = new Version(3, 0, 0),
            Compatibility = PluginCompatibilityReport.Eligible()
        };
        return new MarketplacePackage
        {
            SourceUri = sourceUri,
            PackageId = packageId,
            DisplayName = displayName ?? packageId,
            Publisher = "Acme Publishing",
            Summary = "Test package.",
            Icon = icon,
            Releases = [release],
            BestRelease = release
        };
    }

    private static PluginInstallState PendingState(string pluginId, string pendingVersion) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.PendingRestart,
        PendingVersion = pendingVersion
    };

    private static PluginInstallState ActiveState(string pluginId, string activeVersion) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.Installed,
        ActiveVersion = activeVersion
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

        public List<MarketplaceRelease> StagedReleases { get; } = [];

        public Exception? LoadFailure { get; set; }

        public Func<CancellationToken, Task<PluginCatalogSnapshot>>? Load { get; set; }

        public Func<MarketplaceRelease, Task<PluginInstallResult>>? Install { get; set; }

        public Dictionary<string, PluginInstallState> States { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, CancellationToken cancellationToken)
        {
            if (Load is not null)
            {
                return Load(cancellationToken);
            }

            if (LoadFailure is not null)
            {
                return Task.FromException<PluginCatalogSnapshot>(LoadFailure);
            }

            // Record the snapshot and the install states handed out for that load, not live references.
            LastStates = new Dictionary<string, PluginInstallState>(States, StringComparer.OrdinalIgnoreCase);
            Loads.Add((forceRefresh, Snapshot));
            return Task.FromResult(Snapshot);
        }

        public Task<PluginInstallResult> StageInstallAsync(MarketplaceRelease release, CancellationToken cancellationToken)
        {
            StagedReleases.Add(release);
            return Install?.Invoke(release) ?? Task.FromResult(PluginInstallResult.Failure(
                PluginInstallFailureReason.DownloadFailed,
                "not used by these tests",
                ActiveState(release.PackageId, "1.0.0")));
        }

        private Dictionary<string, PluginInstallState>? LastStates { get; set; }

        public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates() =>
            LastStates ?? States;
    }
}

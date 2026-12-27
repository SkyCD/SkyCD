using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Split Enable/Disable/Install button plus the confirmed Uninstall action of the JetBrains-style plugins page.
/// The uninstaller is always a fake here: no test deletes a real plugin folder.
/// </summary>
public sealed class OptionsPluginActionTests
{
    private const string PluginId = "skycd.plugin.demo";

    [Fact]
    public void EnabledPlugin_ShowsDisableAsPrimaryAction()
    {
        using var vm = CreateViewModel();
        vm.SetPlugins([Plugin("Demo")]);

        Assert.True(Assert.IsType<OptionsPluginItem>(vm.SelectedPlugin).IsEnabled);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginDisableAction), vm.PluginPrimaryActionLabel);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginEnabledActionToolTip),
            vm.PluginPrimaryActionToolTip);
    }

    [Fact]
    public async Task UnavailablePluginShowsAvailabilityWithoutChangingItsEnabledPreference()
    {
        using var vm = CreateViewModel();
        var plugin = new OptionsPluginItem("Demo", "Formats", "demo v1")
        {
            IsAvailable = false,
            IsHostIncompatible = true
        };
        vm.SetPlugins([plugin]);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginIncompatible), plugin.AvailabilityLabel);
        Assert.Equal(plugin.AvailabilityLabel, vm.PluginPrimaryActionLabel);
        Assert.True(vm.CanRunSelectedPluginPrimaryAction);
        Assert.False(vm.ShowPluginUninstallUnavailableMessage);
        string? explanation = null;
        vm.ShowPluginUninstallUnavailableAsync = message =>
        {
            explanation = message;
            return Task.CompletedTask;
        };

        await vm.RunSelectedPluginPrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(vm.PluginUninstallUnavailableMessage, explanation);
        Assert.False(vm.ShowPluginUninstallUnavailableMessage);
        Assert.True(plugin.IsEnabled);
    }

    [Fact]
    public void PrimaryAction_TogglesEnableState_AndPersistsOnlyDisabledIds()
    {
        using var vm = CreateViewModel();
        vm.SetPlugins([Plugin("Demo")]);

        vm.RunSelectedPluginPrimaryActionCommand.Execute(null);

        Assert.False(vm.SelectedPlugin!.IsEnabled);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginEnableAction), vm.PluginPrimaryActionLabel);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginDisabledActionToolTip),
            vm.PluginPrimaryActionToolTip);
        Assert.Equal([PluginId], vm.GetDisabledPluginIds());

        vm.RunSelectedPluginPrimaryActionCommand.Execute(null);

        Assert.True(vm.SelectedPlugin!.IsEnabled);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginDisableAction), vm.PluginPrimaryActionLabel);
        Assert.Empty(vm.GetDisabledPluginIds());
    }

    [Fact]
    public void DisabledPlugin_InitiallyShowsEnableAsPrimaryAction()
    {
        using var vm = CreateViewModel();
        vm.SetDisabledPluginIds([PluginId]);
        vm.SetPlugins([Plugin("Demo")]);

        Assert.False(vm.SelectedPlugin!.IsEnabled);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginEnableAction), vm.PluginPrimaryActionLabel);
    }

    [Fact]
    public void SelectingAnotherPlugin_UpdatesThePrimaryActionLabel()
    {
        using var vm = CreateViewModel();
        vm.SetDisabledPluginIds([PluginId]);
        vm.SetPlugins([Plugin("Demo"), new OptionsPluginItem("Other", "IFileFormatPluginCapability", "other v1", id: "other")]);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginEnableAction), vm.PluginPrimaryActionLabel);

        vm.SelectedPlugin = vm.Plugins[1];

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginDisableAction), vm.PluginPrimaryActionLabel);
    }

    [Fact]
    public async Task NotInstalledMarketplacePackage_ShowsInstallWithoutUninstall()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package(PluginId, "1.0.0")) };
        using var vm = CreateViewModel(service);
        await vm.LoadMarketplaceAsync(forceRefresh: false);

        var item = Assert.Single(vm.FilteredMarketplacePlugins);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginInstallAction), item.StatusLabel);
        Assert.True(item.CanRunPrimaryAction);
        Assert.False(item.CanUninstall);
        Assert.Null(item.InstalledPluginId);
    }

    [Fact]
    public async Task InstalledMarketplacePackage_IsAvailableOnlyInInstalledDetails()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package(PluginId, "1.0.0")) };
        service.States[PluginId] = ActiveState(PluginId, "1.0.0");
        using var vm = CreateViewModel(service);
        vm.SetPlugins([Plugin("Demo")]);
        await vm.LoadMarketplaceAsync(forceRefresh: false);

        Assert.Empty(vm.FilteredMarketplacePlugins);
        var item = Assert.IsType<MarketplacePluginItem>(vm.SelectedInstalledMarketplacePackage);

        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginInstalledAction), item.StatusLabel);
        Assert.True(item.CanUninstall);
        Assert.Equal(PluginId, item.InstalledPluginId);
        Assert.False(item.CanRunPrimaryAction);
    }

    [Fact]
    public async Task Uninstall_RequiresConfirmation_ThenDeletesAndRemovesTheRowWithoutReloading()
    {
        var uninstaller = new FakeUninstaller();
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(uninstaller);
        vm.SetPlugins([Plugin("Demo")]);
        var refreshes = 0;
        var uninstalled = 0;
        vm.RefreshPluginsRequested += (_, _) => refreshes++;
        vm.PluginUninstalled += (_, _) => uninstalled++;

        var answer = new TaskCompletionSource<bool>();
        string? prompt = null;
        vm.ConfirmPluginUninstallAsync = message =>
        {
            prompt = message;
            return answer.Task;
        };
        var request = vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallConfirmation, "Demo"), prompt);
        Assert.Empty(uninstaller.Calls);
        Assert.Single(vm.Plugins);

        answer.SetResult(false);
        await request;
        Assert.Empty(uninstaller.Calls);

        vm.ConfirmPluginUninstallAsync = _ => Task.FromResult(true);
        uninstaller.Result = PluginInstallResult.Success(PluginInstallState.NotInstalled(PluginId));
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal([PluginId], uninstaller.Calls);
        Assert.Empty(vm.Plugins);
        Assert.Empty(vm.FilteredPlugins);
        Assert.Null(vm.SelectedPlugin);
        Assert.Empty(vm.GetDisabledPluginIds());
        Assert.Equal(0, refreshes);
        Assert.Equal(1, uninstalled);
        Assert.False(vm.HasPluginActionAlert);
    }

    [Fact]
    public async Task Uninstall_AnimatesTheRowBeforeDroppingItAndKeepsSiblings()
    {
        var uninstaller = new FakeUninstaller();
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(uninstaller);
        var removed = Plugin("Demo");
        var sibling = new OptionsPluginItem("Other", "IFileFormatPluginCapability", "other v1.0.0",
            id: "skycd.plugin.other", canBeUninstalled: true);
        vm.SetPlugins([removed, sibling]);
        var animationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAnimation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        OptionsPluginItem? animated = null;
        vm.AnimatePluginRemovalAsync = item =>
        {
            animated = item;
            animationStarted.TrySetResult();
            return releaseAnimation.Task;
        };
        var refreshes = 0;
        var uninstalled = 0;
        vm.RefreshPluginsRequested += (_, _) => refreshes++;
        vm.PluginUninstalled += (_, _) => uninstalled++;

        var request = vm.RequestPluginUninstallCommand.ExecuteAsync(null);
        await animationStarted.Task;

        Assert.Same(removed, animated);
        Assert.Equal(2, vm.Plugins.Count);
        Assert.Equal(2, vm.FilteredPlugins.Count);
        Assert.Equal(0, uninstalled);

        releaseAnimation.SetResult();
        await request;

        Assert.Equal(new[] { sibling }, vm.Plugins);
        Assert.Equal(new[] { sibling }, vm.FilteredPlugins);
        Assert.Same(sibling, vm.SelectedPlugin);
        Assert.Equal(0, refreshes);
        Assert.Equal(1, uninstalled);
        Assert.False(vm.IsPluginActionBusy);
        Assert.False(vm.IsPluginPathScanning);
    }

    [Fact]
    public async Task FailedUninstall_KeepsThePluginListedWithItsDisabledState()
    {
        var uninstaller = new FakeUninstaller();
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(uninstaller);
        vm.SetDisabledPluginIds([PluginId]);
        vm.SetPlugins([Plugin("Demo")]);
        var refreshes = 0;
        var uninstalled = 0;
        vm.RefreshPluginsRequested += (_, _) => refreshes++;
        vm.PluginUninstalled += (_, _) => uninstalled++;

        uninstaller.Result = PluginInstallResult.Failure(
            PluginInstallFailureReason.NotCatalogOwned,
            "not catalog owned",
            ActiveState(PluginId, "1.0.0"));
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        var plugin = Assert.Single(vm.Plugins);
        Assert.False(plugin.IsEnabled);
        Assert.Equal([PluginId], vm.GetDisabledPluginIds());
        Assert.Equal(0, refreshes);
        Assert.Equal(0, uninstalled);
        Assert.True(vm.HasPluginActionAlert);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallFailed, "Demo",
            LocalizationService.Current.Get(TextKeys.PluginUninstallNotCatalogOwned)), vm.PluginActionAlertMessage);
    }

    [Fact]
    public async Task Uninstall_ReportsEachRefusalWithItsOwnReason()
    {
        var cases = new (PluginInstallFailureReason Reason, string Key)[]
        {
            (PluginInstallFailureReason.InvalidPluginId, TextKeys.PluginUninstallInvalidId),
            (PluginInstallFailureReason.UnsafeInstallPath, TextKeys.PluginUninstallUnsafePath),
            (PluginInstallFailureReason.DestinationUnavailable, TextKeys.PluginUninstallFilesInUse)
        };

        foreach (var (reason, key) in cases)
        {
            var uninstaller = new FakeUninstaller();
            using var vm = CreateViewModel();
            vm.SetPluginUninstaller(uninstaller);
            vm.SetPlugins([Plugin("Demo")]);

            uninstaller.Result = PluginInstallResult.Failure(reason, "refused", ActiveState(PluginId, "1.0.0"));
            await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

            Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallFailed, "Demo",
                LocalizationService.Current.Get(key)), vm.PluginActionAlertMessage);
            Assert.Single(vm.Plugins);
        }
    }

    [Fact]
    public async Task UninstallFromInstalledPane_ReturnsThePackageToMarketplace()
    {
        var service = new FakeMarketplaceService { Snapshot = SnapshotAt(Package(PluginId, "1.0.0")) };
        service.States[PluginId] = ActiveState(PluginId, "1.0.0");
        var uninstaller = new FakeUninstaller
        {
            Result = PluginInstallResult.Success(PluginInstallState.NotInstalled(PluginId))
        };
        using var vm = CreateViewModel(service);
        vm.SetPluginUninstaller(uninstaller);
        vm.SetPlugins([Plugin("Demo")]);
        await vm.LoadMarketplaceAsync(forceRefresh: false);
        Assert.Empty(vm.FilteredMarketplacePlugins);
        var item = Assert.IsType<MarketplacePluginItem>(vm.SelectedInstalledMarketplacePackage);

        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal([PluginId], uninstaller.Calls);
        Assert.Empty(vm.Plugins);
        Assert.Same(item, Assert.Single(vm.FilteredMarketplacePlugins));
        Assert.False(item.IsInstalled);
        Assert.False(item.CanUninstall);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginInstallAction), item.StatusLabel);
    }

    [Fact]
    public async Task UninstallWithoutInstaller_IsRefusedWithoutConfirmation()
    {
        using var vm = CreateViewModel();
        vm.SetPlugins([Plugin("Demo")]);

        var wasPrompted = false;
        vm.ConfirmPluginUninstallAsync = _ =>
        {
            wasPrompted = true;
            return Task.FromResult(false);
        };
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.False(wasPrompted);
        Assert.Single(vm.Plugins);
    }

    [Fact]
    public async Task ChangingSelectionWhileConfirming_SkipsUninstall()
    {
        using var vm = CreateViewModel();
        var uninstaller = new FakeUninstaller();
        vm.SetPluginUninstaller(uninstaller);
        vm.SetPlugins([Plugin("Demo"), new OptionsPluginItem("Other", "IFileFormatPluginCapability", "other v1", id: "other")]);
        var answer = new TaskCompletionSource<bool>();
        vm.ConfirmPluginUninstallAsync = _ => answer.Task;
        var request = vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        vm.SelectedPlugin = vm.Plugins[1];
        answer.SetResult(true);
        await request;

        Assert.Empty(uninstaller.Calls);
    }

    [Fact]
    public async Task UnavailableCatalogOwnedPlugin_CanStillBeUninstalled()
    {
        var uninstaller = new FakeUninstaller();
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(uninstaller);
        vm.SetPlugins([new OptionsPluginItem("Demo", "Formats", "demo v1", id: PluginId, canBeUninstalled: true)
        {
            IsAvailable = false,
            IsHostIncompatible = true
        }]);

        uninstaller.Result = PluginInstallResult.Success(PluginInstallState.NotInstalled(PluginId));
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal([PluginId], uninstaller.Calls);
        Assert.Empty(vm.Plugins);
    }

    [Fact]
    public async Task PluginBlockedByMissingDependency_CanStillBeUninstalled()
    {
        var uninstaller = new FakeUninstaller();
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(uninstaller);
        vm.SetPlugins([new OptionsPluginItem("Demo", "Formats", "demo v1", id: PluginId, canBeUninstalled: true)
        {
            IsAvailable = false,
            RequiredPluginIds = ["skycd.plugin.missing"]
        }]);
        Assert.False(vm.SelectedPlugin!.IsEnabled);

        uninstaller.Result = PluginInstallResult.Success(PluginInstallState.NotInstalled(PluginId));
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal([PluginId], uninstaller.Calls);
        Assert.Empty(vm.Plugins);
    }

    [Fact]
    public async Task ExternallyInstalledPlugin_ExplainsRemovalInsteadOfOfferingUninstall()
    {
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(new FakeUninstaller());
        vm.SetPlugins([Plugin("Demo", canBeUninstalled: false)]);

        Assert.False(vm.CanUninstallSelectedPlugin);
        Assert.True(vm.HasPluginUninstallUnavailableMessage);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.PluginUninstallNotManaged),
            vm.PluginUninstallUnavailableMessage);

        var wasPrompted = false;
        vm.ConfirmPluginUninstallAsync = _ =>
        {
            wasPrompted = true;
            return Task.FromResult(false);
        };
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.False(wasPrompted);
    }

    [Fact]
    public void ExternalInstall_IsRemovableOnlyWhenTheRemovalServiceIsAttached()
    {
        using var vm = CreateViewModel();
        vm.SetPlugins([ExternalPlugin()]);

        Assert.False(vm.CanUninstallSelectedPlugin);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallNotManagedFolder,
            "/plugins/abeMeda"), vm.PluginUninstallUnavailableMessage);

        vm.SetExternalPluginRemoval(new FakeExternalRemoval());

        Assert.True(vm.CanUninstallSelectedPlugin);
        Assert.False(vm.HasPluginUninstallUnavailableMessage);
        Assert.True(vm.HasPluginFileActions);
    }

    [Fact]
    public async Task ExternalInstall_RemovalDeletesTheFolderAndTheRow()
    {
        const string folder = "/plugins/abeMeda";
        var removal = new FakeExternalRemoval
        {
            Result = new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.Removed, folder)
        };
        using var vm = CreateViewModel();
        vm.SetExternalPluginRemoval(removal);
        vm.SetPlugins([ExternalPlugin(folder)]);

        string? prompt = null;
        vm.ConfirmPluginUninstallAsync = message =>
        {
            prompt = message;
            return Task.FromResult(true);
        };
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallExternalConfirmation, "Demo"), prompt);
        Assert.Equal([PluginId], removal.Calls);
        Assert.Empty(vm.Plugins);
        Assert.False(vm.HasPluginActionAlert);
    }

    [Fact]
    public async Task ExternalInstall_KeptFilesStayInTheListWithTheFolder()
    {
        const string folder = "/plugins/abeMeda";
        var removal = new FakeExternalRemoval
        {
            Result = new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesKept, folder)
        };
        using var vm = CreateViewModel();
        vm.SetExternalPluginRemoval(removal);
        vm.SetPlugins([ExternalPlugin(folder)]);

        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Single(vm.Plugins);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallExternalFilesKept, "Demo",
            folder), vm.PluginActionAlertMessage);
    }

    [Fact]
    public async Task ExternalInstall_MissingFilesDropOnlyTheRegistration()
    {
        var removal = new FakeExternalRemoval
        {
            Result = new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesAlreadyGone)
        };
        using var vm = CreateViewModel();
        vm.SetExternalPluginRemoval(removal);
        vm.SetPlugins([ExternalPlugin()]);

        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Empty(vm.Plugins);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallExternalFilesAlreadyGone,
            "Demo"), vm.PluginActionAlertMessage);
    }

    [Fact]
    public async Task ExternalInstall_FailedRemovalKeepsTheRowAndExplainsWhy()
    {
        var removal = new FakeExternalRemoval
        {
            Result = new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.Failed,
                FailureReason: PluginInstallFailureReason.DestinationUnavailable)
        };
        using var vm = CreateViewModel();
        vm.SetExternalPluginRemoval(removal);
        vm.SetPlugins([ExternalPlugin()]);

        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.Single(vm.Plugins);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallFailed, "Demo",
            LocalizationService.Current.Get(TextKeys.PluginUninstallFilesInUse)), vm.PluginActionAlertMessage);
    }

    [Fact]
    public void ExternallyInstalledPlugin_ShowsItsFolderInTheRemovalExplanation()
    {
        var folder = Path.Combine(Path.GetTempPath(), "skycd-plugin-demo");
        using var vm = CreateViewModel();
        vm.SetPlugins([new OptionsPluginItem("Demo", "Formats", "demo v1", id: PluginId,
            canBeUninstalled: false, pluginFolder: folder)]);

        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallNotManagedFolder, folder),
            vm.PluginUninstallUnavailableMessage);
        Assert.True(vm.HasSelectedPluginFolder);
    }

    [Fact]
    public async Task EnabledDependent_BlocksUninstallingItsDependency()
    {
        using var vm = CreateViewModel();
        vm.SetPluginUninstaller(new FakeUninstaller());
        var dependency = new OptionsPluginItem("Provider", "Formats", "provider v1", id: "skycd.plugin.provider",
            canBeUninstalled: true);
        var dependent = new OptionsPluginItem("Consumer", "Formats", "consumer v1", id: PluginId)
        {
            RequiredPluginIds = ["skycd.plugin.provider"]
        };
        vm.SetPlugins([dependency, dependent]);
        vm.SelectedPlugin = dependency;

        var wasPrompted = false;
        vm.ConfirmPluginUninstallAsync = _ =>
        {
            wasPrompted = true;
            return Task.FromResult(false);
        };
        await vm.RequestPluginUninstallCommand.ExecuteAsync(null);

        Assert.False(wasPrompted);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.PluginUninstallDependencyInUse,
            dependency.Name, dependent.Name), vm.PluginActionAlertMessage);
    }

    [Fact]
    public void OpenPluginFolder_UsesTheHostOpenerOnlyForAnExistingFolder()
    {
        var folder = Directory.CreateTempSubdirectory("skycd-plugin-folder-").FullName;
        try
        {
            var opened = new List<string>();
            using var vm = CreateViewModel();
            vm.SetPluginFolderOpener(opened.Add);
            vm.SetPlugins([new OptionsPluginItem("Demo", "Formats", "demo v1", id: PluginId,
                canBeUninstalled: false, pluginFolder: folder)]);

            Assert.True(vm.OpenSelectedPluginFolderCommand.CanExecute(null));
            vm.OpenSelectedPluginFolderCommand.Execute(null);

            Assert.Equal([folder], opened);
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    private static OptionsPluginItem Plugin(string name, bool canBeUninstalled = true) =>
        new(name, "IFileFormatPluginCapability", "demo v1.0.0", id: PluginId, canBeUninstalled: canBeUninstalled);

    private static OptionsPluginItem ExternalPlugin(string folder = "/plugins/abeMeda") =>
        new("Demo", "IFileFormatPluginCapability", "demo v1.0.0", id: PluginId, canBeUninstalled: false,
            pluginFolder: folder, isExternalInstall: true);

    private static OptionsDialogViewModel CreateViewModel(FakeMarketplaceService? service = null)
    {
        var vm = new OptionsDialogViewModel(["English"])
        {
            ConfirmPluginUninstallAsync = _ => Task.FromResult(true)
        };
        if (service is not null)
        {
            vm.SetPluginMarketplace(service);
        }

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
            DisplayName = packageId,
            Publisher = "Acme Publishing",
            Summary = "Test package.",
            Releases = [release],
            BestRelease = release
        };
    }

    private static PluginInstallState ActiveState(string pluginId, string activeVersion) => new()
    {
        PluginId = pluginId,
        PackageId = pluginId,
        Status = PluginInstallOperationStatus.Installed,
        ActiveVersion = activeVersion
    };

    private sealed class FakeUninstaller : IPluginPackageUninstaller
    {
        public List<string> Calls { get; } = [];

        public PluginInstallResult Result { get; set; } =
            PluginInstallResult.Success(PluginInstallState.NotInstalled(PluginId));

        public Task<PluginInstallResult> UninstallAsync(string pluginId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(pluginId);
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeExternalRemoval : IExternalPluginRemovalService
    {
        public List<string> Calls { get; } = [];

        public ExternalPluginRemovalResult Result { get; set; } =
            new(ExternalPluginRemovalStatus.FilesAlreadyGone);

        public Task<ExternalPluginRemovalResult> RemoveAsync(string pluginId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(pluginId);
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeMarketplaceService : IPluginMarketplaceService
    {
        public PluginCatalogSnapshot Snapshot { get; set; } = new()
        {
            ResolvedAt = DateTimeOffset.UnixEpoch,
            CatalogStatus = PluginCatalogStatus.Loaded,
            CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Loaded)
        };

        public Dictionary<string, PluginInstallState> States { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot);

        public Task<PluginInstallResult> StageInstallAsync(MarketplaceRelease release,
            CancellationToken cancellationToken) =>
            Task.FromResult(PluginInstallResult.Failure(PluginInstallFailureReason.DownloadFailed,
                "not used by these tests", ActiveState(release.PackageId, "1.0.0")));

        public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates() => States;
    }
}

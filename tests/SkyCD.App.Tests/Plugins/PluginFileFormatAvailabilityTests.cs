using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.Plugins;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Scopes;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Host.SettingsFixture;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;
using PluginConfiguration = SkyCD.Plugin.Runtime.Configuration;

namespace SkyCD.App.Tests;

/// <summary>
/// Enabling or disabling a file-format plugin in Options must move the Open and Save As gates in the same
/// session, including a marketplace install staged while the dialog is open.
/// </summary>
[Collection("ProcessGlobalState")]
public sealed class PluginFileFormatAvailabilityTests : IDisposable
{
    private const string PluginAssemblyFileName = "SkyCD.Plugin.Sample.CatalogFixture.dll";

    private readonly TestWorkspace workspace = new();
    private readonly DatabaseManager databaseManager = new();
    private readonly PluginManager originalManager = ServiceProvider.Resolve<PluginManager>();
    private readonly PluginConfiguration.PluginConfigurationManager originalConfigurationManager =
        ServiceProvider.Resolve<PluginConfiguration.PluginConfigurationManager>();
    private readonly PluginManager pluginManager;

    private string pluginFolder => workspace.Root;

    public PluginFileFormatAvailabilityTests()
    {
        databaseManager.Connect("default", workspace.CreateDirectory("plugin-state"));
        var repositories = new RepositoryManager(databaseManager);
        pluginManager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Default),
            new DiscoveredPluginFactory(), repositories.For<PluginDocument>());
        var configurationStore = new PluginConfiguration.PluginConfigurationStore(repositories.For<PluginConfigurationDocument>());
        // The synchronizer refreshes the global plugin services, so register this test's managers there.
        ServiceProvider.RegisterInstance(pluginManager);
        ServiceProvider.RegisterInstance(new PluginConfiguration.PluginConfigurationManager(pluginManager));
        PluginRuntimeScope.Refresh();
    }

    public void Dispose()
    {
        // Unload the copied DLL before removing the workspace on Windows.
        var empty = workspace.CreateDirectory("empty");
        pluginManager.Discover(empty, ServiceProvider.Resolve<NuGetVersion>());
        ServiceProvider.RegisterInstance(originalManager);
        ServiceProvider.RegisterInstance(originalConfigurationManager);
        PluginRuntimeScope.Refresh();
        databaseManager.Dispose();
        DeleteDirectory(pluginFolder);
        workspace.Dispose();
    }

    [Fact]
    public void StartupDiscovery_FindsPluginInstalledInLegacyMarketplaceRoot()
    {
        var previousStateDirectory =
            Environment.GetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable);
        try
        {
            var stateRoot = workspace.CreateDirectory("legacy-state");
            Environment.SetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable,
                stateRoot);
            var legacyPlugin = workspace.CreateDirectory(
                Path.Combine(stateRoot, "plugins", "SkyCD.Plugin.Sample.CatalogFixture"));
            CopyPluginAssembly(legacyPlugin);
            var configuredFolder = workspace.CreateDirectory("configured");

            CreateSynchronizer().DiscoverPlugins(configuredFolder);

            Assert.Contains(pluginManager.AvailablePlugins, plugin => plugin.Id == "SkyCD.TestFixtures.Catalog");
        }
        finally
        {
            Environment.SetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable,
                previousStateDirectory);
        }
    }

    [Fact]
    public void StartupDiscovery_FindsFileFormatPluginWhenConfiguredFolderIsMissing()
    {
        var fallbackFolder = workspace.CreateDirectory("Plugins");
        CopyPluginAssembly(fallbackFolder);
        var originalDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(workspace.Root);
            CreateSynchronizer().DiscoverPlugins(Path.Combine(pluginFolder, "missing"));

            Assert.Contains(pluginManager.AvailablePlugins, plugin => plugin.Id == "SkyCD.TestFixtures.Catalog");
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
        }
    }

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public void Discovery_RequiresLegacyScdProviderForCompressedText()
    {
        const string assemblyFileName = "SkyCD.Plugin.FileFormat.CompressedTextSkyCD.dll";
        File.Copy(Path.Combine(AppContext.BaseDirectory, assemblyFileName),
            Path.Combine(pluginFolder, assemblyFileName));

        var manager = CreateSynchronizer().Synchronize(pluginFolder);

        Assert.Contains(pluginManager.AvailablePlugins, plugin => plugin.Id == "SkyCD.Plugin.Legacy.Cscd");
        Assert.Empty(manager.GetOpenFormats());
        Assert.Empty(manager.GetSaveFormats());

        const string providerAssembly = "SkyCD.Plugin.FileFormat.LegacySkyCD.dll";
        File.Copy(Path.Combine(AppContext.BaseDirectory, providerAssembly), Path.Combine(pluginFolder, providerAssembly));
        CreateSynchronizer().DiscoverPlugins(pluginFolder);
        pluginManager.SavePluginEnabledStates([("SkyCD.Plugin.Legacy.Scd", true), ("SkyCD.Plugin.Legacy.Cscd", true)]);
        manager = CreateSynchronizer().Synchronize(pluginFolder);
        Assert.Contains(manager.GetOpenFormats(), format => format.FormatId == "legacy-cscd");
        Assert.Contains(manager.GetSaveFormats(), format => format.FormatId == "legacy-cscd");
    }
#endif

    [Fact]
    public void OptionsDiscovery_KeepsContributedSettingsAvailableWhenConfiguredFolderIsMissing()
    {
        const string pluginId = FixtureConfigurationCapability.Id;
        var fallbackFolder = workspace.CreateDirectory("Plugins");
        var fixtureAssemblyPath = typeof(FixtureConfigurationCapability).Assembly.Location;
        File.Copy(fixtureAssemblyPath, Path.Combine(fallbackFolder, Path.GetFileName(fixtureAssemblyPath)));
        var missingFolder = Path.Combine(pluginFolder, "missing");
        var synchronizer = CreateSynchronizer();
        var originalDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(workspace.Root);
            synchronizer.DiscoverPlugins(missingFolder);
            pluginManager.SavePluginEnabledStates([(pluginId, true)]);

            pluginManager.ApplyDiscovery(synchronizer.BuildDiscovery(missingFolder));

            using var options = new OptionsDialogViewModel(["English"]);
            options.SetPlugins(pluginManager.GetPluginDescriptors().Select(plugin => new OptionsPluginItem(
                plugin.Name, "test", "test", id: plugin.Id, isEnabled: plugin.IsEnabled)));
            options.SetPluginConfigurations(ServiceProvider.Resolve<PluginConfigurationManager>(), TimeSpan.FromSeconds(1));
            var categoryId = OptionsPluginPage.GetCategoryId(pluginId, FixtureConfigurationCapability.PageId);
            options.RestoreSettingCategory(categoryId);
            options.SettingsSearchText = FixtureConfigurationCapability.Title;

            Assert.Equal(categoryId, options.SelectedSettingCategory?.Id);
            Assert.Contains(options.FilteredSettingCategories, category => category.Id == categoryId);
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
        }
    }

    [Fact]
    public async Task OptionsAccepted_SavesStatesRediscoversAndPushesAvailability()
    {
        CopyPluginAssembly(pluginFolder);
        var synchronizer = CreateSynchronizer();
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        var pluginId = DiscoverPluginId(synchronizer);

        // Options unchecked the plugins: the dialog saves the states, re-discovers and pushes.
        pluginManager.SavePluginEnabledStates([(pluginId, false)]);
        var manager = synchronizer.Synchronize(pluginFolder);
        PluginRuntimeSynchronizer.PushAvailability(viewModel, manager);

        Assert.False(viewModel.OpenCatalogCommand.CanExecute(null));
        Assert.False(viewModel.SaveCatalogAsCommand.CanExecute(null));
        Assert.False(FileItem(viewModel, "file_open").IsEnabled);
        Assert.False(FileItem(viewModel, "file_save_as").IsEnabled);

        // Options checked them again: the same path must re-enable both gates without a restart.
        await synchronizer.ApplyPendingInstallsAsync();
        pluginManager.SavePluginEnabledStates([(pluginId, true)]);
        manager = synchronizer.Synchronize(pluginFolder);
        PluginRuntimeSynchronizer.PushAvailability(viewModel, manager);

        Assert.True(viewModel.OpenCatalogCommand.CanExecute(null));
        Assert.True(viewModel.SaveCatalogAsCommand.CanExecute(null));
        Assert.True(FileItem(viewModel, "file_open").IsEnabled);
        Assert.True(FileItem(viewModel, "file_save_as").IsEnabled);
    }

    [Fact]
    public async Task OptionsAccepted_ActivatesMarketplaceInstallStagedInTheSameSession()
    {
        var installer = new StagedPluginInstaller(pluginFolder, Path.Combine(AppContext.BaseDirectory, PluginAssemblyFileName));
        var synchronizer = CreateSynchronizer(installer);
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        // Nothing readable or writable is installed yet.
        var manager = synchronizer.Synchronize(pluginFolder);
        PluginRuntimeSynchronizer.PushAvailability(viewModel, manager);
        Assert.False(viewModel.OpenCatalogCommand.CanExecute(null));
        Assert.False(viewModel.SaveCatalogAsCommand.CanExecute(null));

        // The marketplace staged a package while the dialog was open; accepting Options applies it.
        installer.Stage();
        await synchronizer.ApplyPendingInstallsAsync();
        manager = synchronizer.Synchronize(pluginFolder);
        PluginRuntimeSynchronizer.PushAvailability(viewModel, manager);

        Assert.True(viewModel.OpenCatalogCommand.CanExecute(null));
        Assert.True(viewModel.SaveCatalogAsCommand.CanExecute(null));
        Assert.True(FileItem(viewModel, "file_open").IsEnabled);
        Assert.True(FileItem(viewModel, "file_save_as").IsEnabled);
    }

    [Fact]
    public void Startup_AppliesPendingInstallsWithoutCapturingTheDesktopContext()
    {
        var installer = new StagedPluginInstaller(pluginFolder, Path.Combine(AppContext.BaseDirectory, PluginAssemblyFileName));
        var synchronizer = CreateSynchronizer(installer);
        installer.Stage();
        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            synchronizer.ApplyPendingInstallsAtStartup();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Assert.Null(installer.ApplyContext);
        Assert.True(File.Exists(Path.Combine(pluginFolder, PluginAssemblyFileName)));
    }

    private PluginRuntimeSynchronizer CreateSynchronizer(IPluginPackageInstaller? installer = null)
    {
        return new PluginRuntimeSynchronizer(
            pluginManager,
            installer ?? new StagedPluginInstaller(pluginFolder, Path.Combine(AppContext.BaseDirectory, PluginAssemblyFileName)),
            new NuGetVersion(3, 0, 0), new PluginActivationService(new AppBackgroundServiceHost([])));
    }

    private string DiscoverPluginId(PluginRuntimeSynchronizer synchronizer)
    {
        synchronizer.Synchronize(pluginFolder);
        return Assert.Single(pluginManager.Plugins).Id;
    }

    private static MainMenuItemViewModel FileItem(MainWindowViewModel viewModel, string key)
    {
        return Assert.Single(viewModel.FileMenuItems, item => item.Key == key);
    }

    private static void DeleteDirectory(string path)
    {
        for (var attempt = 0; attempt < 8 && Directory.Exists(path); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static void CopyPluginAssembly(string targetDirectory)
    {
        var source = Path.Combine(AppContext.BaseDirectory, PluginAssemblyFileName);
        File.Copy(source, Path.Combine(targetDirectory, PluginAssemblyFileName), overwrite: true);
    }

    /// <summary>Copies a package into the plugin root only when pending operations are applied.</summary>
    private sealed class StagedPluginInstaller(string pluginFolder, string stagedAssemblyPath) : IPluginPackageInstaller
    {
        private bool isStaged;

        public SynchronizationContext? ApplyContext { get; private set; }

        public void Stage() => isStaged = true;

        public Task<PluginInstallResult> StageInstallAsync(PluginPackageRequest request,
            CancellationToken cancellationToken = default)
        {
            isStaged = true;
            return Task.FromResult(PluginInstallResult.Success(new PluginInstallState
            {
                PluginId = request.NormalizedPackageId,
                Status = PluginInstallOperationStatus.PendingRestart,
                PendingVersion = request.NormalizedVersion
            }));
        }

        public async Task<IReadOnlyList<PluginInstallResult>> ApplyPendingAsync(CancellationToken cancellationToken = default)
        {
            ApplyContext = SynchronizationContext.Current;
            await Task.Yield();
            if (!isStaged)
            {
                return [];
            }

            isStaged = false;
            File.Copy(stagedAssemblyPath, Path.Combine(pluginFolder, Path.GetFileName(stagedAssemblyPath)),
                overwrite: true);
            return
            [
                PluginInstallResult.Success(new PluginInstallState
                {
                    PluginId = "SkyCD.TestFixtures.Catalog",
                    Status = PluginInstallOperationStatus.Installed
                })
            ];
        }

        public Task<PluginInstallResult> CancelPendingAsync(string pluginId,
            CancellationToken cancellationToken = default)
        {
            isStaged = false;
            return Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
        }
    }
}

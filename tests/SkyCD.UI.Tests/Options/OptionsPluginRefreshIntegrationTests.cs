using NuGet.Versioning;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Scopes;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Host.SettingsFixture;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2558: the Options plug-in list refresh ran the whole discovery pass through
/// <c>MainWindow.ScanPluginsAsync</c>, which resolved app-scope services (<c>ConfiguredPluginInstaller</c>
/// and friends) through the static <see cref="ServiceProvider"/> facade. The facade only sees the host and
/// plug-in containers, so the pass threw <c>UnableToResolveUnknownService</c>, the dialog reported
/// "Could not refresh the plug-in list" and Installed stayed at (0) even though the folder held a plug-in.
/// This drives the real refresh through the real app container and a discoverable plug-in, so the list and
/// the contributed configuration page must load. The container-scope unit guard only proves the source has
/// no offending call; this proves the end-to-end pass succeeds at runtime.
/// </summary>
public sealed class OptionsPluginRefreshIntegrationTests
{
    [AvaloniaFact]
    public async Task OpenOptions_UsesRuntimeSnapshot_AndExplicitRefreshStillDiscoversPlugins()
    {
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        services.RegisterInstance(new NuGetVersion(3, 0, 0), ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        var pluginFolder = Directory.CreateDirectory(Path.Combine(sandbox.Root, "plugins")).FullName;
        var fixture = typeof(FixtureConfigurationCapability).Assembly.Location;
        File.Copy(fixture, Path.Combine(pluginFolder, Path.GetFileName(fixture)));

        var optionsRepository =
            (AppOptionsDocumentRepository)services.Resolve<RepositoryManager>().For<AppOptionsDocument>();
        var options = optionsRepository.GetOrCreateAppOptions();
        options.PluginPath = pluginFolder;
        optionsRepository.Save(AppOptionsDocument.DocumentId, options);

        var pluginManager = services.Resolve<PluginManager>();
        pluginManager.SavePluginEnabledStates([(FixtureConfigurationCapability.Id, true)]);
        pluginManager.Discover(pluginFolder, services.Resolve<NuGetVersion>());
        PluginRuntimeScope.Refresh();
        var runtimeChanges = 0;
        void OnRuntimeChanged(object? sender, EventArgs args) => runtimeChanges++;
        pluginManager.PluginsChanged += OnRuntimeChanged;

        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = viewModel;
        window.Show();
        OptionsWindow? optionsWindow = null;
        try
        {
            viewModel.OpenOptionsCommand.Execute(null);
            PumpUntil(() =>
                (optionsWindow = window.OwnedWindows.OfType<OptionsWindow>().FirstOrDefault()) is not null);

            Assert.NotNull(optionsWindow);
            var dialog = Assert.IsType<OptionsDialogViewModel>(optionsWindow!.DataContext);
            Assert.Equal(pluginFolder, dialog.PluginPath);

            PumpUntil(() => !dialog.IsPluginPathScanning);
            Assert.False(dialog.PluginScanFailed);
            Assert.Contains(dialog.Plugins, plugin => plugin.Id == FixtureConfigurationCapability.Id);
            Assert.Equal(0, runtimeChanges);

            // An explicit refresh still takes the real discovery and activation path.
            var scan = dialog.ReloadPluginsAsync();
            PumpUntilCompleted(scan);
            await scan;

            Assert.Equal(1, runtimeChanges);
            Assert.False(dialog.IsPluginPathScanning);
            // The reported failure: the pass threw and the dialog surfaced the retry banner.
            Assert.False(dialog.PluginScanFailed);
            // Installed (0) was the symptom; a discovered plug-in must reach the list.
            Assert.Contains(dialog.Plugins, plugin => plugin.Id == FixtureConfigurationCapability.Id);
            // The contributed page loads only when the scan resolves PluginConfigurationManager and wires it.
            Assert.Contains(dialog.SettingCategories,
                category => category.Id == OptionsPluginPage.GetCategoryId(FixtureConfigurationCapability.Id, FixtureConfigurationCapability.PageId));
        }
        finally
        {
            pluginManager.PluginsChanged -= OnRuntimeChanged;
            optionsWindow?.Close();
            PumpUntil(() => optionsWindow is null || !window.OwnedWindows.Contains(optionsWindow));
            window.DataContext = null;
            window.Close();
            ResetGlobalPluginRuntime(services, sandbox);
        }
    }

    [AvaloniaFact]
    public async Task Uninstall_RemovesOnlyTheRowAndRefreshesTheRuntimeWithoutRescanningTheList()
    {
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);

        var pluginFolder = Directory.CreateDirectory(Path.Combine(sandbox.Root, "plugins")).FullName;
        var pluginDirectory = Directory.CreateDirectory(
            Path.Combine(pluginFolder, FixtureConfigurationCapability.Id)).FullName;
        var fixture = typeof(FixtureConfigurationCapability).Assembly.Location;
        var copiedAssembly = Path.Combine(pluginDirectory, Path.GetFileName(fixture));
        File.Copy(fixture, copiedAssembly);

        var optionsRepository =
            (AppOptionsDocumentRepository)services.Resolve<RepositoryManager>().For<AppOptionsDocument>();
        var options = optionsRepository.GetOrCreateAppOptions();
        options.PluginPath = pluginFolder;
        optionsRepository.Save(AppOptionsDocument.DocumentId, options);

        var pluginManager = services.Resolve<PluginManager>();
        var emptyFolder = Directory.CreateDirectory(Path.Combine(sandbox.Root, "empty-runtime")).FullName;
        pluginManager.Discover(emptyFolder, services.Resolve<NuGetVersion>());
        var descriptors = services.Resolve<IRepository<PluginDocument>>();
        descriptors.Save(FixtureConfigurationCapability.Id, new PluginDocument
        {
            Id = FixtureConfigurationCapability.Id,
            Name = "Fixture Configuration",
            Version = "1.0.0",
            AssemblyPath = Path.GetFileName(copiedAssembly),
            InstallFolder = pluginDirectory,
            IsEnabled = true,
            IsAvailable = true,
            LastDiscoveredAt = DateTimeOffset.UtcNow
        });
        PluginRuntimeScope.Refresh();
        var runtimeChanges = 0;
        void OnRuntimeChanged(object? sender, EventArgs args) => runtimeChanges++;
        pluginManager.PluginsChanged += OnRuntimeChanged;

        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = viewModel;
        window.Show();
        OptionsWindow? optionsWindow = null;
        try
        {
            viewModel.OpenOptionsCommand.Execute(null);
            PumpUntil(() =>
                (optionsWindow = window.OwnedWindows.OfType<OptionsWindow>().FirstOrDefault()) is not null);

            Assert.NotNull(optionsWindow);
            var dialog = Assert.IsType<OptionsDialogViewModel>(optionsWindow!.DataContext);
            PumpUntil(() => !dialog.IsPluginPathScanning);
            var plugin = Assert.Single(dialog.Plugins, candidate => candidate.Id == FixtureConfigurationCapability.Id);
            dialog.SelectedPlugin = plugin;
            Assert.True(dialog.CanUninstallSelectedPlugin);
            dialog.ConfirmPluginUninstallAsync = _ => Task.FromResult(true);
            var scanningDuringUninstall = false;
            dialog.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(OptionsDialogViewModel.IsPluginPathScanning) &&
                    dialog.IsPluginPathScanning)
                {
                    scanningDuringUninstall = true;
                }
            };

            var uninstall = dialog.RequestPluginUninstallCommand.ExecuteAsync(null);
            PumpUntilCompleted(uninstall);
            await uninstall;

            Assert.False(scanningDuringUninstall);
            Assert.False(dialog.IsPluginPathScanning);
            Assert.DoesNotContain(dialog.Plugins, candidate => candidate.Id == FixtureConfigurationCapability.Id);
            Assert.DoesNotContain(dialog.SettingCategories,
                category => category.Id == OptionsPluginPage.GetCategoryId(
                    FixtureConfigurationCapability.Id, FixtureConfigurationCapability.PageId));
            Assert.False(File.Exists(copiedAssembly));
            Assert.False(Directory.Exists(pluginDirectory));
            PumpUntil(() => runtimeChanges == 1 &&
                pluginManager.Plugins.All(candidate => candidate.Id != FixtureConfigurationCapability.Id));
        }
        finally
        {
            pluginManager.PluginsChanged -= OnRuntimeChanged;
            optionsWindow?.Close();
            PumpUntil(() => optionsWindow is null || !window.OwnedWindows.Contains(optionsWindow));
            window.DataContext = null;
            window.Close();
            ResetGlobalPluginRuntime(services, sandbox);
        }
    }

    /// <summary>
    /// Discovery mutates the process-global plug-in runtime; put it back on an empty folder so the next
    /// test in the assembly does not inherit this one's plug-in.
    /// </summary>
    private static void ResetGlobalPluginRuntime(IContainer services, AppDataSandbox sandbox)
    {
        var empty = Directory.CreateDirectory(Path.Combine(sandbox.Root, "reset-empty")).FullName;
        services.Resolve<PluginManager>().Discover(empty, services.Resolve<NuGetVersion>());
        PluginRuntimeScope.Refresh();
        // Discovery loaded the plug-in into a collectible context. Force that context to unload here rather
        // than on a deferred finalizer: the headless session shares one render loop across every test, and a
        // later background unload destabilizes it, faulting an unrelated test's isolated-app setup.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Dispatcher.UIThread.RunJobs();
    }

    // The scan posts its continuations to the UI dispatcher while discovery runs on the thread pool, so the
    // pump must stay on the UI thread: RunJobs drains the posted continuations and the sleep lets the
    // background pass advance. Awaiting with ConfigureAwait(false) would leave the UI thread and RunJobs
    // would then fault with a cross-thread access error.
    private static void PumpUntil(Func<bool> condition, int timeoutMs = 30_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "The Options dialog did not reach the expected state in time.");
    }

    private static void PumpUntilCompleted(Task task, int timeoutMs = 120_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(task.IsCompleted, "The plug-in refresh did not finish in time.");
    }
}

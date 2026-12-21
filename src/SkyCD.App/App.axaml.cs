using SkyCD.Core.Media;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Core.Localization;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.App.Connectivity;
using SkyCD.App.Icons;
using SkyCD.App.InternetSources;
using SkyCD.App.PluginHost;
using SkyCD.App.Views;
using SkyCD.App.Marketplace;
using SkyCD.App.StatusBar;
using SkyCD.Cli.Automation;
using SkyCD.App.Plugins;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Core.BackgroundServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Core.Versioning;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Services;

namespace SkyCD.App;

public partial class App : Avalonia.Application
{
    private IContainer? appServiceProvider;
    private PluginManager? pluginManager;
    private AppBackgroundServiceHost? backgroundServiceHost;
    private IClassicDesktopStyleApplicationLifetime? desktopLifetime;
    private Task backgroundServicesStarted = Task.CompletedTask;
    private int shutdownDrainState;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string? lastOpenedCatalogPath = null;
            var databaseInitializationIsActive = false;
            var startupPluginFailures = new ConcurrentQueue<PluginFailure>();
            PluginFailure.Reported += startupPluginFailures.Enqueue;
            try
            {
                appServiceProvider = CreateAppServiceProvider();
                databaseInitializationIsActive = true;
                appServiceProvider.Resolve<DatabaseManager>();
                databaseInitializationIsActive = false;
                var optionsRepository = (AppOptionsDocumentRepository)appServiceProvider.Resolve<RepositoryManager>().For<AppOptionsDocument>();
                var options = optionsRepository.GetOrCreateAppOptions();
                ApplyPluginRepositorySources(appServiceProvider.Resolve<PluginCatalog>(),
                    options.PluginRepositorySources);
                lastOpenedCatalogPath = appServiceProvider.Resolve<RepositoryManager>().For<CatalogWorkingStateDocument>()
                    .Get(CatalogWorkingStateDocument.DocumentId)?.LastOpenedCatalogPath;
                LocalizationService.Current.SetLanguage(options.Language);
                RemoteCatalogMessages.Provider = new LocalizationRemoteCatalogMessageProvider();
                StatusIconCatalog.RegisterKeys(StatusIconResolver.GetAllKeys());
                InitializePlugins(appServiceProvider.Resolve<RepositoryManager>());
                InitializeDefaultStatuses(appServiceProvider.Resolve<RepositoryManager>());
                InitializeDefaultScanExclusionRules(appServiceProvider.Resolve<RepositoryManager>());
                backgroundServiceHost = appServiceProvider.Resolve<AppBackgroundServiceHost>();
                var openCatalogState = appServiceProvider.Resolve<OpenCatalogState>();
                openCatalogState.Changed += OnOpenCatalogChanged;
                openCatalogState.LiveSourceFoldersChanged += OnLiveSourceFoldersChanged;
                var mainWindowViewModel = appServiceProvider.Resolve<MainWindowViewModel>();
                mainWindowViewModel.AttachOpenCatalogState(openCatalogState, ServiceProvider.Resolve<CatalogServiceHost>());
                mainWindowViewModel.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
                mainWindowViewModel.RefreshPluginModalServices(ServiceProvider.Resolve<ModalExtensionManager>());
                RefreshMediaServices(mainWindowViewModel);
                mainWindowViewModel.RefreshMetadataWorkflow(ServiceProvider.Resolve<MediaExtensionManager>());
                mainWindowViewModel.RefreshContentFilterServices(
                    ServiceProvider.Resolve<ContentFilterExtensionManager>());
                mainWindowViewModel.RefreshCatalogFeatureServices(ServiceProvider.Resolve<CatalogFeatureExtensionManager>());
                var mainWindow = appServiceProvider.Resolve<MainWindow>();
                mainWindow.DataContext = mainWindowViewModel;
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;

                desktopLifetime = desktop;
                desktop.ShutdownRequested += OnShutdownRequested;
                desktop.Exit += (_, _) => appServiceProvider.Dispose();
                desktop.MainWindow = mainWindow;
                mainWindow.Opened += (_, _) =>
                {
                    while (startupPluginFailures.TryDequeue(out var failure))
                    {
                        mainWindow.ReportStartupPluginFailure(failure);
                    }
                };
                backgroundServicesStarted = StartBackgroundServicesAsync(backgroundServiceHost,
                    appServiceProvider.Resolve<ILogger<AppBackgroundServiceHost>>());
            }
            catch (Exception exception) when (DatabaseRecoveryWindow.IsDatabaseFailure(
                                                   exception, databaseInitializationIsActive))
            {
                Program.LogDesktopFailure(LogLevel.Error, "database startup", exception);
                try { appServiceProvider?.Resolve<DatabaseManager>().GetDatabase().Dispose(); }
                catch (Exception) { /* The database may never have opened. */ }
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                desktop.MainWindow = new DatabaseRecoveryWindow(exception, lastOpenedCatalogPath);
            }
            catch (Exception exception)
            {
                Program.LogDesktopFailure(LogLevel.Error, "desktop startup", exception);
                try { appServiceProvider?.Dispose(); }
                catch (Exception) { /* Startup failed; cleanup must not hide the visible error. */ }
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                desktop.MainWindow = new StartupErrorWindow(exception);
            }
            finally
            {
                PluginFailure.Reported -= startupPluginFailures.Enqueue;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartBackgroundServicesAsync(
        AppBackgroundServiceHost host, ILogger<AppBackgroundServiceHost> logger)
    {
        try
        {
            await host.StartAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to start background services.");
        }
    }

    private async void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        if (Volatile.Read(ref shutdownDrainState) == 2)
        {
            return;
        }

        e.Cancel = true;
        if (Interlocked.CompareExchange(ref shutdownDrainState, 1, 0) != 0)
        {
            return;
        }

        if (backgroundServiceHost is { } host)
        {
            try
            {
                await host.StopAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                // The host already logs per-service failures; never block exit on drain errors.
                appServiceProvider?.Resolve<ILoggerFactory>().CreateLogger(typeof(App).FullName!)
                    .LogError(exception, "Failed to drain background services.");
            }
        }

        Volatile.Write(ref shutdownDrainState, 2);
        desktopLifetime?.Shutdown();
    }

    private static void ApplyPluginRepositorySources(PluginCatalog catalog, IReadOnlyList<string>? sources)
    {
        catalog.SetRepositorySources((sources ?? [])
            .Select(static url => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null)
            .OfType<Uri>());
    }

    private void InitializePlugins(RepositoryManager repositoryManager)
    {
        var appOptionsRepository = (AppOptionsDocumentRepository)repositoryManager.For<AppOptionsDocument>();
        var options = appOptionsRepository.GetOrCreateAppOptions();
        var pluginPath = options.PluginPath;
        MainWindowViewModel ResolveActiveCatalog() =>
            (desktopLifetime?.MainWindow as MainWindow)?.ActiveCaptureViewModel
            ?? appServiceProvider!.Resolve<MainWindowViewModel>();

        var catalogState = appServiceProvider!.Resolve<OpenCatalogState>();
        var exportHost = new CatalogSaveHostApi(repositoryManager, catalogState,
            ServiceProvider.Resolve<PluginManager>, ServiceProvider.Resolve<FileFormatManager>);
        var catalogHost = new CatalogServiceHost(catalogState,
            ResolveActiveCatalog, (source, exception) => PluginFailure.Publish(source, "catalog", exception),
            () => CatalogSaveHostApi.GetCatalogSecretPropertyNames(ServiceProvider.Resolve<PluginManager>()),
            appServiceProvider.Resolve<AppBackgroundServiceHost>(),
            () => desktopLifetime?.MainWindow is MainWindow window
                ? window.EnsureActiveCatalogPasswordAsync()
                : Task.FromResult(false),
            appServiceProvider.Resolve<DatabaseManager>());
        appServiceProvider.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance<PluginCatalogCollectionResolver>(catalogHost.ForPlugin);
        ServiceProvider.RegisterInstance<UserInterfaceServiceResolver>(_ => new UserInterfaceService(
            ResolveActiveCatalog, ServiceProvider.ResolveHost<DesktopStatusBarService>(),
            () => ApplicationLifetime as IClassicDesktopStyleApplicationLifetime));
        ServiceProvider.RegisterInstance<IFileFormatService>(exportHost.FileFormats);
        ServiceProvider.RegisterInstance<SkyCD.SDK.Capabilities.Menu.IHostCommandApi>(new HostMenuCommands(ResolveActiveCatalog));
        var pluginManager = ServiceProvider.Resolve<PluginManager>();
        ServiceProvider.RegisterInstance<IPluginIconResolver>(IconArtworkResolver.Shared);
        var translations = appServiceProvider!.Resolve<PluginTranslationRegistry>();
        // Options can show a plugin as soon as it is enabled in the draft, before the runtime activates it.
        pluginManager.PluginsChanged += (_, _) => translations.Refresh(pluginManager.AvailablePlugins);
        pluginManager.PluginsChanged += (_, _) => Dispatcher.UIThread.Post(async () =>
            await SynchronizeLiveSourcesAsync(pluginManager));
        // Staged catalog installs and updates become visible to assembly discovery only here, before the scan.
        ServiceProvider.RegisterInstance<ICliCommandService>(new CliCommandService(pluginManager));
        AppOptionsMigration.MigrateAppOptions(appOptionsRepository, options,
            ServiceProvider.Resolve<PluginConfigurationStore>());
        var synchronizer = appServiceProvider.Resolve<PluginRuntimeSynchronizer>();
        synchronizer.ApplyPendingInstallsAtStartup();
        synchronizer.DiscoverPlugins(pluginPath);

        ServiceProvider.ReregisterPluginsService();
        InitializePluginConsumers(pluginManager);
        this.pluginManager = pluginManager;
        synchronizer.ActivatePlugins();
    }

    internal static async Task SynchronizeLiveSourcesAsync(PluginManager manager)
    {
        try
        {
            await ServiceProvider.Resolve<CatalogServiceHost>().SynchronizeAsync(GetLiveSources(manager));
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(typeof(CatalogServiceHost), "catalog", exception);
        }
    }

    internal static void RefreshMediaServices(MainWindowViewModel viewModel)
    {
        var plugins = ServiceProvider.Resolve<PluginManager>();
        viewModel.RefreshMediaServices(ServiceProvider.Resolve<MediaExtensionManager>(),
            ServiceProvider.Resolve<IMediaRootMetadataProvider>(), ServiceProvider.Resolve<IndexWorkItemSequence>(),
            plugins.GetCapabilities<ICatalogFileSource>(), CatalogSaveHostApi.GetCatalogSecretPropertyNames(plugins));
    }

    internal static IReadOnlyCollection<(string PluginId, ILiveSource Source)> GetLiveSources(PluginManager manager) =>
        manager.Plugins.SelectMany(plugin => plugin.Capabilities.OfType<ILiveSource>()
            .Select(source => (plugin.Id, source))).ToArray();

    private void OnLiveSourceFoldersChanged(object? sender, EventArgs args)
    {
        if (pluginManager is { } manager)
        {
            Dispatcher.UIThread.Post(async () => await SynchronizeLiveSourcesAsync(manager));
        }
    }

    private void OnOpenCatalogChanged(object? sender, OpenCatalogChange change)
    {
        if (change == OpenCatalogChange.Closed)
        {
            OnLiveSourceFoldersChanged(sender, EventArgs.Empty);
        }
    }

    // Refresh MIME registrations for the current plugin discovery snapshot.
    internal void InitializePluginConsumers(PluginManager pluginManager)
    {
        var mimeTypes = appServiceProvider!.Resolve<MimeTypeRegistry>();
        var options = (AppOptionsDocumentRepository)appServiceProvider.Resolve<RepositoryManager>().For<AppOptionsDocument>();
        mimeTypes.SetOverrides(options.GetOrCreateAppOptions().MimeTypeMappings ?? []);
        mimeTypes.Refresh(pluginManager.AvailablePlugins.SelectMany(plugin => plugin.Capabilities));
        appServiceProvider.Resolve<MediaExtensionManager>().SetExtensionMimeTypeResolver(mimeTypes.ResolveExtension);
    }

    private sealed class HostMenuCommands(Func<MainWindowViewModel> resolveCatalog) : SkyCD.SDK.Capabilities.Menu.IHostCommandApi
    {
        public Task NavigateToNodeAsync(long nodeId, CancellationToken cancellationToken = default) =>
            resolveCatalog().ReportCaptureMessageAsync(LocalizationService.Current.Format(TextKeys.NavigatedToNode, nodeId), cancellationToken);

        public Task NotifyAsync(string message, CancellationToken cancellationToken = default) =>
            resolveCatalog().ReportCaptureMessageAsync(message, cancellationToken);
    }

    internal sealed class UserInterfaceService(Func<MainWindowViewModel> resolveCatalog,
        DesktopStatusBarService statusBar, Func<IClassicDesktopStyleApplicationLifetime?> resolveDesktop) : IUserInterfaceService
    {
        public IReadOnlyList<IDetailsColumn> AvailableDetailsColumns => resolveCatalog().GetDetailsColumns()
            .Where(column => column.SupportedExpressions.Count > 0).ToArray();

        public IDisposable ShowStatusMessage(string text) => statusBar.ShowMessage(text);

        public IStatusBarProgress ShowStatusProgressBar(double? maximum = null, string? text = null) => statusBar.ShowProgress(maximum, text);

        public IReadOnlyDictionary<string, IPluginConfigurationPage> AvailableConfigurationPages =>
            ServiceProvider.Resolve<PluginConfigurationManager>().GetRegistrations().ToDictionary(
                registration => OptionsPluginPage.GetCategoryId(registration.PluginId, registration.ConfigurationId),
                registration => (IPluginConfigurationPage)new RegisteredConfigurationPage(registration.Page,
                    token => OpenOptionsPageAsync(registration.PluginId, registration.ConfigurationId, token)),
                StringComparer.OrdinalIgnoreCase);

        private Task OpenOptionsPageAsync(string targetPluginId, string pageId, CancellationToken cancellationToken) =>
            Dispatcher.UIThread.InvokeAsync(() => OpenOptionsPageOnUiThreadAsync(targetPluginId, pageId), DispatcherPriority.Normal, cancellationToken)
                .GetTask().Unwrap();

        private Task OpenOptionsPageOnUiThreadAsync(string targetPluginId, string pageId)
        {
            if (resolveDesktop() is not { MainWindow: MainWindow mainWindow } desktop) return Task.CompletedTask;
            var registration = ServiceProvider.Resolve<PluginConfigurationManager>().GetRegistrations().FirstOrDefault(candidate =>
                string.Equals(candidate.PluginId, targetPluginId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(candidate.ConfigurationId, pageId, StringComparison.OrdinalIgnoreCase));
            if (registration is null) return Task.CompletedTask;
            var owner = desktop.Windows.FirstOrDefault(window => window.IsActive) ?? mainWindow;
            return mainWindow.ShowContributedOptionsAsync(OptionsPluginPage.GetCategoryId(targetPluginId, pageId), owner);
        }

        private sealed class RegisteredConfigurationPage(IPluginConfigurationPage page,
            Func<CancellationToken, Task> openAsync) : IPluginConfigurationPage
        {
            public string Title => page.Title;
            public string? Group => page.Group;
            public int Order => page.Order;
            public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default) =>
                page.CreatePageAsync(cancellationToken);
            public Task OpenAsync(CancellationToken cancellationToken = default) => openAsync(cancellationToken);
        }

    }

    private static void InitializeDefaultStatuses(RepositoryManager repositoryManager)
    {
        var statusRepository = (StatusVariantDocumentRepository)repositoryManager.For<StatusVariantDocument>();
        statusRepository.EnsureDefaultStatuses();
    }

    private static void InitializeDefaultScanExclusionRules(RepositoryManager repositoryManager)
    {
        var scanRuleRepository =
            (ScanExclusionRuleDocumentRepository)repositoryManager.For<ScanExclusionRuleDocument>();
        scanRuleRepository.EnsureDefaultRules();
    }

    /// <summary>
    /// Builds the app-scope container. Services registered here are invisible to the static
    /// <see cref="ServiceProvider"/> facade, so app-scope consumers must be resolved from this container.
    /// </summary>
    internal static IContainer CreateAppServiceProvider()
    {
        ServiceProvider.RegisterInstance(new DesktopStatusBarService());
        ServiceProvider.RegisterInstance<ILocalizationService>(LocalizationService.Current);
        ServiceProvider.RegisterInstance<PluginMenuExceptionTranslator>(
            (pluginId, exception) => LocalizationService.Current.FindExceptionTranslation(exception, pluginId));
        ServiceProvider.RegisterInstance<PluginTranslationResolver>(
            namespaceName =>
                    {
                        var scope = LocalizationService.Current.ForNamespace(namespaceName);
                        return (key => scope.Get(key), (key, arguments) => scope.Format(key, arguments));
                    });
        ServiceProvider.RegisterInstance<INetworkAvailability>(NetworkAvailability.Current);
        return ServiceProvider.RegisterChildContainer(static registrator =>
        {
            registrator.Register<IMediaDriveProvider, SystemMediaDriveProvider>(Reuse.Singleton);
            registrator.RegisterDelegate<AppBackgroundServiceHost>(static resolver =>
                new AppBackgroundServiceHost([], resolver.Resolve<ILogger<AppBackgroundServiceHost>>()), Reuse.Singleton);
            registrator.Register<PluginActivationService>(Reuse.Singleton);
            registrator.Register<PluginTranslationRegistry>(Reuse.Singleton);
            registrator.RegisterDelegate<ConfiguredPluginInstaller>(static resolver => new ConfiguredPluginInstaller(
                (AppOptionsDocumentRepository)resolver.Resolve<RepositoryManager>().For<AppOptionsDocument>(),
                resolver.Resolve<HostVersionProvider>(),
                resolver.Resolve<ILogger<PluginInstallService>>(),
                resolver.Resolve<SkyCD.Plugin.Runtime.ExternalRuntimes.ExternalRuntimeService>()), Reuse.Singleton);
            registrator.RegisterDelegate<IPluginPackageInstaller>(
                static resolver => resolver.Resolve<ConfiguredPluginInstaller>(), Reuse.Singleton,
                ifAlreadyRegistered: IfAlreadyRegistered.Replace);
            registrator.RegisterDelegate<IPluginInstallStateSource>(
                static resolver => resolver.Resolve<ConfiguredPluginInstaller>(), Reuse.Singleton,
                ifAlreadyRegistered: IfAlreadyRegistered.Replace);
            registrator.RegisterDelegate<IPluginPackageUninstaller>(
                static resolver => resolver.Resolve<ConfiguredPluginInstaller>(), Reuse.Singleton,
                ifAlreadyRegistered: IfAlreadyRegistered.Replace);
            registrator.RegisterDelegate<ExternalPluginRemovalService>(static resolver =>
                new ExternalPluginRemovalService(
                    new ExternalPluginRemovalContext(
                        resolver.Resolve<PluginManager>(),
                        resolver.Resolve<ConfiguredPluginInstaller>()),
                    resolver.Resolve<ILogger<ExternalPluginRemovalService>>()), Reuse.Singleton);
            registrator.RegisterDelegate<IExternalPluginRemovalService>(
                static resolver => resolver.Resolve<ExternalPluginRemovalService>(), Reuse.Singleton);
            registrator.Register<PluginMarketplaceService>(Reuse.Singleton);
            registrator.Register<OpenCatalogState>(Reuse.Singleton);
            registrator.Register<PluginRuntimeSynchronizer>(Reuse.Singleton);
            registrator.Register<MainWindowViewModel>(Reuse.Singleton);
            registrator.Register<MainWindow>(Reuse.Singleton);
        });
    }

    /// <summary>
    /// Completes when the initial background-service start pass has finished.
    /// </summary>
    public Task BackgroundServicesStarted => backgroundServicesStarted;
}

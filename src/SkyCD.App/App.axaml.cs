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
using SkyCD.App.Mcp;
using SkyCD.App.Plugins;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Core.BackgroundServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Marketplace.Services;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Catalog;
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
    private McpServerHost? mcpServerHost;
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
                lastOpenedCatalogPath = options.LastOpenedCatalogPath;
                LocalizationService.Current.SetLanguage(options.Language);
                RemoteCatalogMessages.Provider = new LocalizationRemoteCatalogMessageProvider();
                StatusIconCatalog.RegisterKeys(StatusIconResolver.GetAllKeys());
                InitializePlugins(appServiceProvider.Resolve<RepositoryManager>());
                InitializeDefaultStatuses(appServiceProvider.Resolve<RepositoryManager>());
                InitializeDefaultScanExclusionRules(appServiceProvider.Resolve<RepositoryManager>());
                InitializeDefaultAiScanExclusions(appServiceProvider.Resolve<RepositoryManager>());
                mcpServerHost = appServiceProvider.Resolve<McpServerHost>();
                backgroundServiceHost = appServiceProvider.Resolve<AppBackgroundServiceHost>();
                var openCatalogState = appServiceProvider.Resolve<OpenCatalogState>();
                openCatalogState.Changed += OnOpenCatalogChanged;
                openCatalogState.LiveSourceFoldersChanged += OnLiveSourceFoldersChanged;
                var mainWindowViewModel = appServiceProvider.Resolve<MainWindowViewModel>();
                mainWindowViewModel.AttachOpenCatalogState(openCatalogState, ServiceProvider.Resolve<CatalogServiceHost>());
                var descriptionManager = ServiceProvider.Resolve<DescriptionExtensionManager>();
                descriptionManager.SelectImplementation(options.AiDescriptionImplementation);
                mainWindowViewModel.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
                RefreshMediaServices(mainWindowViewModel);
                mainWindowViewModel.RefreshDescriptionServices(descriptionManager,
                    ServiceProvider.Resolve<MediaExtensionManager>());
                mainWindowViewModel.RefreshContentFilterServices(
                    ServiceProvider.Resolve<ContentFilterExtensionManager>());
                mainWindowViewModel.RefreshCatalogFeatureServices(ServiceProvider.Resolve<CatalogFeatureExtensionManager>());
                var mainWindow = appServiceProvider.Resolve<MainWindow>();
                mainWindow.DataContext = mainWindowViewModel;
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;

                desktopLifetime = desktop;
                desktop.ShutdownRequested += OnShutdownRequested;
                desktop.Exit += (_, _) =>
                {
                    // Last-resort cleanup for shutdown paths that never raised ShutdownRequested.
                    mcpServerHost?.Dispose();
                    appServiceProvider.Dispose();
                };
                desktop.MainWindow = mainWindow;
                mainWindow.Opened += (_, _) =>
                {
                    while (startupPluginFailures.TryDequeue(out var failure))
                    {
                        mainWindow.ReportStartupPluginFailure(failure);
                    }
                };
                backgroundServicesStarted = StartBackgroundServicesAsync(backgroundServiceHost, options,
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
        AppBackgroundServiceHost host, AppOptionsDocument options, ILogger<AppBackgroundServiceHost> logger)
    {
        try
        {
            await host.StartAsync(CancellationToken.None);
            await ApplyMcpSettingsAsync(options, CancellationToken.None);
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

        try
        {
            PluginRuntimeSynchronizer.DeactivatePlugins();
        }
        catch (Exception exception)
        {
            appServiceProvider?.Resolve<ILoggerFactory>().CreateLogger(typeof(App).FullName!)
                .LogError(exception, "Failed to stop plugin capabilities.");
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
            appServiceProvider.Resolve<AppBackgroundServiceHost>());
        appServiceProvider.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance<PluginCatalogServiceResolver>(catalogHost.ForPlugin);
        ServiceProvider.RegisterInstance<UserConfigurationServiceResolver>(pluginId => new UserConfigurationService(this, pluginId));
        ServiceProvider.RegisterInstance<IFileFormatService>(exportHost.FileFormats);
        var pluginManager = ServiceProvider.Resolve<PluginManager>();
        ServiceProvider.RegisterInstance<IPluginIconResolver>(IconArtworkResolver.Shared);
        var translations = appServiceProvider!.Resolve<PluginTranslationRegistry>();
        // Options can show a plugin as soon as it is enabled in the draft, before the runtime activates it.
        pluginManager.PluginsChanged += (_, _) => translations.Refresh(pluginManager.AvailablePlugins);
        pluginManager.PluginsChanged += (_, _) => Dispatcher.UIThread.Post(async () =>
            await SynchronizeLiveSourcesAsync(pluginManager));
        // Staged catalog installs and updates become visible to assembly discovery only here, before the scan.
        PluginServiceRegistrator.ApplyPendingOperationsBeforeDiscoveryAsync(
                appServiceProvider!.Resolve<IPluginPackageInstaller>())
            .GetAwaiter()
            .GetResult();

        appServiceProvider.Resolve<PluginRuntimeSynchronizer>().DiscoverPlugins(pluginPath);

        ServiceProvider.ReregisterPluginsService();
        InitializePluginConsumers(pluginManager);
        this.pluginManager = pluginManager;
        PluginRuntimeSynchronizer.ActivatePlugins(pluginManager);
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
            ServiceProvider.Resolve<IMediaTargetMetadataProvider>(), ServiceProvider.Resolve<IndexWorkItemSequence>(),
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

    // Hands each plugin capability the host-owned APIs before its services are used. Failures are isolated per
    // capability so one bad plugin cannot stop the others from receiving their APIs. Re-discovery creates new
    // capability instances, so hosts must call this again after every plugin runtime sync.
    internal void InitializePluginConsumers(PluginManager pluginManager)
    {
        var catalogProvider = (ICatalogRepositoryProvider)appServiceProvider!.Resolve<OpenCatalogState>();
        var mimeTypes = appServiceProvider.Resolve<MimeTypeRegistry>();
        var options = (AppOptionsDocumentRepository)appServiceProvider.Resolve<RepositoryManager>().For<AppOptionsDocument>();
        mimeTypes.SetOverrides(options.GetOrCreateAppOptions().MimeTypeMappings ?? []);
        mimeTypes.Refresh(pluginManager.AvailablePlugins.SelectMany(plugin => plugin.Capabilities));
        foreach (var consumer in pluginManager.AvailablePlugins.SelectMany(plugin => plugin.Capabilities)
                     .OfType<IMimeTypeRegistryConsumer>())
        {
            try { consumer.InitializeMimeTypeRegistry(mimeTypes); }
            catch (Exception exception) { PluginFailure.Publish(consumer.GetType(), "mime-types", exception); }
        }
        foreach (var plugin in pluginManager.Plugins)
        {
            foreach (var consumer in plugin.Capabilities.OfType<ICatalogRepositoryConsumer>())
            {
                try { consumer.InitializeCatalogRepository(catalogProvider); }
                catch (Exception exception) { PluginFailure.Publish(consumer.GetType(), "catalog", exception); }
            }
        }
    }

    private sealed class UserConfigurationService(App app, string pluginId) : IUserConfigurationService
    {
        public Task OpenPageAsync(string pageId, CancellationToken cancellationToken = default) =>
            Dispatcher.UIThread.InvokeAsync(() => OpenPageOnUiThreadAsync(pageId), DispatcherPriority.Normal, cancellationToken)
                .GetTask().Unwrap();

        private Task OpenPageOnUiThreadAsync(string pageId)
        {
            if (app.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
                desktop.MainWindow is not MainWindow mainWindow)
            {
                return Task.CompletedTask;
            }

            var registration = ServiceProvider.Resolve<PluginConfigurationManager>().GetRegistrations()
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.PluginId, pluginId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(candidate.Descriptor.ConfigurationId, pageId, StringComparison.OrdinalIgnoreCase));
            if (registration is null)
            {
                return Task.CompletedTask;
            }

            var owner = desktop.Windows.FirstOrDefault(window => window.IsActive) ?? mainWindow;
            var category = OptionsPluginPage.GetCategoryId(registration.PluginId, registration.Descriptor.ConfigurationId);
            return mainWindow.ShowContributedOptionsAsync(category, owner);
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

    private static void InitializeDefaultAiScanExclusions(RepositoryManager repositoryManager)
    {
        var aiScanExclusionRepository =
            (AiScanExclusionDocumentRepository)repositoryManager.For<AiScanExclusionDocument>();
        aiScanExclusionRepository.EnsureDefaultEntries();
    }

    /// <summary>
    /// Builds the app-scope container. Services registered here are invisible to the static
    /// <see cref="ServiceProvider"/> facade, so app-scope consumers must be resolved from this container.
    /// </summary>
    internal static IContainer CreateAppServiceProvider()
    {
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
            registrator.Register<McpServerHost>(Reuse.Singleton);
            registrator.RegisterDelegate<InternetSourceRefreshService>(static resolver =>
                new InternetSourceRefreshService(
                    static () => ((Avalonia.Application.Current?.ApplicationLifetime as
                        IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow)?.ActiveInternetSourceCatalog,
                    resolver.Resolve<PluginManager>(),
                    resolver.Resolve<ILogger<InternetSourceRefreshService>>(),
                    () => resolver.Resolve<CatalogServiceHost>(IfUnresolved.ReturnDefault)), Reuse.Singleton);
            registrator.RegisterDelegate<AppBackgroundServiceHost>(static resolver =>
                new AppBackgroundServiceHost(
                    [resolver.Resolve<InternetSourceRefreshService>()],
                    resolver.Resolve<ILogger<AppBackgroundServiceHost>>()), Reuse.Singleton);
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
            registrator.Register<MimeTypeRegistry>(Reuse.Singleton);
            registrator.Register<PluginRuntimeSynchronizer>(Reuse.Singleton);
            registrator.Register<MainWindowViewModel>(Reuse.Singleton);
            registrator.Register<MainWindow>(Reuse.Singleton);
        });
    }

    /// <summary>
    /// Completes when the initial background-service start pass has finished.
    /// </summary>
    public Task BackgroundServicesStarted => backgroundServicesStarted;

    public async Task ApplyMcpSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (appServiceProvider is null)
        {
            return;
        }

        var repositoryManager = appServiceProvider.Resolve<RepositoryManager>();
        var appOptionsRepository = (AppOptionsDocumentRepository)repositoryManager.For<AppOptionsDocument>();
        var options = appOptionsRepository.GetOrCreateAppOptions();
        await ApplyMcpSettingsAsync(options, cancellationToken);
    }

    private async Task ApplyMcpSettingsAsync(AppOptionsDocument options, CancellationToken cancellationToken)
    {
        if (mcpServerHost is null || backgroundServiceHost is null)
        {
            return;
        }

        mcpServerHost.UpdateConfiguration(options.IsMcpServerEnabled, options.McpPort, options.ExposedMcpTools);
        if (options.IsMcpServerEnabled)
        {
            await backgroundServiceHost.AttachAsync(mcpServerHost, cancellationToken, reapply: true);
        }
        else
        {
            await backgroundServiceHost.DetachAsync(mcpServerHost, cancellationToken);
        }
    }

    public (bool IsRunning, string? BaseUrl) GetMcpStatus()
    {
        if (mcpServerHost is null)
        {
            return (false, null);
        }

        return (mcpServerHost.IsRunning, mcpServerHost.BaseUrl);
    }

    /// <summary>Discovers the MCP tools the Options page lists; returns none before the host is resolved.</summary>
    public Task<IReadOnlyList<SkyCD.Cli.Mcp.CliMcpToolDescriptor>> GetMcpToolsAsync(
        CancellationToken cancellationToken = default)
    {
        return mcpServerHost is null
            ? Task.FromResult<IReadOnlyList<SkyCD.Cli.Mcp.CliMcpToolDescriptor>>([])
            : mcpServerHost.ListToolsAsync(cancellationToken);
    }
}

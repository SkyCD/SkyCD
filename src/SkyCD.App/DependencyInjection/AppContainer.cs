using System;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.App.Connectivity;
using SkyCD.App.Marketplace;
using SkyCD.App.Plugins;
using SkyCD.App.StatusBar;
using SkyCD.App.Views;
using SkyCD.Core.BackgroundServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.Localization;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Core.Versioning;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.SDK.Networking;
using SkyCD.UI.Localization;

namespace SkyCD.App.DependencyInjection;

internal static class AppContainer
{
    private static readonly Lazy<IContainer> HostContainer = new(() =>
    {
        var container = ServiceProvider.RegisterHostServices(RegisterSharedServices);
        container.Resolve<ILocalizationService>();
        return container;
    });

    /// <summary>
    /// Returns the process-owned host container or creates a desktop scope owned by the caller.
    /// </summary>
    public static IContainer CreateContainer(bool desktop = false)
    {
        var host = HostContainer.Value;
        return desktop ? CreateDesktopScope() : host;
    }

    private static void RegisterSharedServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<ILocalizationService>(static _ =>
        {
            var localizer = LocalizationService.Current;
            localizer.RegisterEmbeddedCoreCatalog(typeof(AppContainer).Assembly, "SkyCD.App.Translations.");
            CoreTranslations.Register(localizer);
            localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");

            return localizer;
        }, Reuse.Singleton);
    }

    private static IContainer CreateDesktopScope()
    {
        ServiceProvider.RegisterInstance(new DesktopStatusBarService());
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
}

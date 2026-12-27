using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.App.Connectivity;
using SkyCD.App.Icons;
using SkyCD.Cli.Automation;
using SkyCD.App.Marketplace;
using SkyCD.App.Plugins;
using SkyCD.App.StatusBar;
using SkyCD.App.Views;
using SkyCD.Core.BackgroundServices;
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
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.SDK.Console;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.Networking;
using SkyCD.SDK.UI;
using SkyCD.UI.Localization;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class DesktopServiceRegistrator
{
    internal static void RegisterHostServices(IRegistrator registrator)
    {
        registrator.RegisterInstance(new DesktopStatusBarService(), ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterInstance<PluginMenuExceptionTranslator>(
            (pluginId, exception) => LocalizationService.Current.FindExceptionTranslation(exception, pluginId),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        LocalizationServiceRegistrator.RegisterPluginTranslationResolver(registrator, LocalizationService.Current);
        registrator.RegisterInstance<INetworkAvailability>(NetworkAvailability.Current,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    internal static PluginManager RegisterPluginHostServices(IContainer desktop, CatalogServiceHost catalogHost,
        IFileFormatService fileFormats, UserInterfaceServiceResolver userInterface)
    {
        desktop.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance(catalogHost);
        ServiceProvider.RegisterInstance<PluginCatalogCollectionResolver>(catalogHost.ForPlugin);
        ServiceProvider.RegisterInstance(userInterface);
        ServiceProvider.RegisterInstance(fileFormats);
        var pluginManager = ServiceProvider.Resolve<PluginManager>();
        ServiceProvider.RegisterInstance<IPluginIconResolver>(IconArtworkResolver.Shared);
        ServiceProvider.RegisterInstance<IConsoleCommandService>(new CliCommandService(pluginManager));
        return pluginManager;
    }

    internal static void RegisterServices(IRegistrator registrator)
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
        registrator.RegisterDelegate<MainWindowViewModel>(static resolver => new MainWindowViewModel(
            resolver.Resolve<RepositoryManager>(), resolver.Resolve<BuiltInMenuActionFactory>()), Reuse.Singleton);
        registrator.Register<MainWindow>(Reuse.Singleton);
    }
}

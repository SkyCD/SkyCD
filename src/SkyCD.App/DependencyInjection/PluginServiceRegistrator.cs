using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Media;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Modal;
using SkyCD.SDK.UI.Modal;
using System;
using System.IO;
using System.Linq;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.UI.Localization;
using Microsoft.Extensions.Logging;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Core.Versioning;
using SkyCD.Core.Storage;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.Documents;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Marketplace;
using SkyCD.Plugin.Runtime.Marketplace.Documents;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Plugin.Runtime.Marketplace.Repositories;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.Plugin.Runtime.Marketplace.Transport;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Database.Catalog.Properties;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Scanning.Metadata.Suggestions;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Scanning.ContentFiltering;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Console;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.Networking;
using SkyCD.SDK.UI;


namespace SkyCD.App.DependencyInjection;

public sealed class PluginServiceRegistrator
{
    private static readonly MetadataWorkQueue ProcessMetadataQueue = new();

    /// <summary>Overrides local application data for the catalog plugin root, staging area and receipts.</summary>
    public const string PluginStateDirectoryEnvironmentVariable = "SKYCD_PLUGIN_STATE_DIRECTORY";

    /// <summary>
    /// Applies every pending catalog plugin operation. Hosts call it once per process, before the first
    /// <c>PluginManager.Discover</c>, so a staged install or update becomes visible to assembly discovery.
    /// </summary>
    public static async Task<IReadOnlyList<PluginInstallResult>> ApplyPendingOperationsBeforeDiscoveryAsync(
        IPluginPackageInstaller installer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installer);
        return await installer.ApplyPendingAsync(cancellationToken).ConfigureAwait(false);
    }

    public void RegisterServices(IRegistrator registrator)
    {
        registrator.Register<AssembliesListFactory>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<AppPluginStorageApiFactory>(Reuse.Singleton);
        registrator.RegisterDelegate<ExternalRuntimeService>(static resolver => new ExternalRuntimeService(
            (IRepository<RuntimeUsageDocument>)resolver.Resolve<RepositoryManager>().For<RuntimeUsageDocument>()),
            Reuse.Singleton);
        registrator.RegisterDelegate<MimeTypeRegistry>(static resolver =>
        {
            var registry = new MimeTypeRegistry();
            if (resolver.Resolve<RepositoryManager>(IfUnresolved.ReturnDefault) is { } repositories)
            {
                var options = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();
                registry.SetOverrides(options.GetOrCreateAppOptions().MimeTypeMappings ?? []);
            }

            return registry;
        }, Reuse.Singleton);
        registrator.RegisterDelegate<DiscoveredPluginFactory>(static resolver =>
            new DiscoveredPluginFactory(
                () => resolver.Resolve<IPluginIconResolver>(IfUnresolved.ReturnDefault)
                    ?? DiscoveredPluginFactory.HeadlessIconResolver,
                resolver.Resolve<HostVersionProvider>().Current,
                resolver.Resolve<INetworkAvailability>(IfUnresolved.ReturnDefault),
                resolveDataStorage: pluginId => resolver.Resolve<AppPluginStorageApiFactory>().ForPlugin(pluginId),
                resolveTranslations: namespaceName => resolver
                    .Resolve<PluginTranslationResolver>(IfUnresolved.ReturnDefault)?.Invoke(namespaceName),
                loggerFactory: resolver.Resolve<ILoggerFactory>(IfUnresolved.ReturnDefault),
                resolveUserInterfaceService: pluginId => resolver.Resolve<UserInterfaceServiceResolver>(IfUnresolved.ReturnDefault)?.Invoke(pluginId)
                    ?? DiscoveredPluginFactory.HeadlessUserInterfaceService,
                resolveCatalogCollectionProvider: () => resolver.Resolve<PluginCatalogCollectionResolver>(IfUnresolved.ReturnDefault),
                resolveFileFormatServiceProvider: () => resolver.Resolve<IFileFormatService>(IfUnresolved.ReturnDefault),
                resolveRuntimeService: pluginId => resolver.Resolve<ExternalRuntimeService>().ForPlugin(pluginId),
                resolveCliCommandService: () => resolver.Resolve<IConsoleCommandService>(IfUnresolved.ReturnDefault),
                resolveMimeTypeCollection: () => resolver.Resolve<MimeTypeRegistry>(),
                resolveActionLogCollection: () => resolver.Resolve<IActionLogCollection>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IRepository<PluginDocument>>(static resolver =>
        {
            var repositoryManager = resolver.Resolve<RepositoryManager>();
            return (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>();
        }, Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IRepository<PluginConfigurationDocument>>(static resolver =>
        {
            var repositoryManager = resolver.Resolve<RepositoryManager>();
            return (IRepository<PluginConfigurationDocument>)repositoryManager.For<PluginConfigurationDocument>();
        }, Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<PluginConfigurationStore>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<PluginConfigurationManager>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Catalog plugin installs stage outside the discovery root and activate on the next startup, before
        // PluginManager.Discover enumerates the plugin root.
        registrator.RegisterDelegate<IPluginPackageInstaller>(static resolver =>
            new PluginInstallService(
                CreatePluginInstallLayout(resolver.Resolve<HostVersionProvider>()),
                resolver.Resolve<HostVersionProvider>().Current,
                resolver.Resolve<ILogger<PluginInstallService>>(),
                runtimeOptions: PluginRuntimeProfile.Options,
                lifecycle: new PluginInstallLifecycle(resolver.Resolve<ExternalRuntimeService>())),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IPluginInstallStateSource>(
            resolver => (IPluginInstallStateSource)resolver.Resolve<IPluginPackageInstaller>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IPluginPackageUninstaller>(
            resolver => (IPluginPackageUninstaller)resolver.Resolve<IPluginPackageInstaller>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<PluginCatalogOptions>(static resolver =>
                PluginCatalogDefaults.CreateOptions(resolver.Resolve<HostVersionProvider>().Current),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<PluginRepositorySourceStore>(static resolver =>
                new PluginRepositorySourceStore(resolver.Resolve<PluginCatalogOptions>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<CouchbasePluginCatalogCache>(static resolver =>
        {
            var repositories = resolver.Resolve<RepositoryManager>();
            return new CouchbasePluginCatalogCache(repositories.For<MarketplaceCatalogDocument>(),
                repositories.For<MarketplaceManifestDocument>(),
                (MarketplacePackageSearchRepository)repositories.For<MarketplacePackageSearchDocument>());
        }, Reuse.Singleton);
        registrator.RegisterDelegate<PluginCatalog>(static resolver => new PluginCatalog(
                resolver.Resolve<PluginCatalogOptions>(),
                resolver.Resolve<CouchbasePluginCatalogCache>(), resolver.Resolve<PluginRepositorySourceStore>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.Register<PluginManager>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    /// <summary>
    /// Catalog plugin root and hidden staging root defaults. Staging lives in the local application data state
    /// folder and never below the plugin root, so assembly discovery cannot see downloaded packages.
    /// </summary>
    public static PluginInstallLayout CreatePluginInstallLayout(HostVersionProvider? hostVersionProvider = null)
    {
        var stateRoot = Environment.GetEnvironmentVariable(PluginStateDirectoryEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(stateRoot))
        {
            stateRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SkyCD",
                "plugin-state");
        }

        var hostVersion = hostVersionProvider?.Current.ToString() ?? "0.0.0";
        return new PluginInstallLayout(
            Path.Combine(stateRoot, "plugins"),
            Path.Combine(stateRoot, "staging", hostVersion));
    }

    private static IReadOnlyList<MediaProvider> ReadMetadataProviders(IEnumerable<DiscoveredPlugin> plugins)
    {
        var providers = new List<MediaProvider>();
        foreach (var plugin in plugins)
        {
            foreach (var gatherer in plugin.Capabilities.OfType<IMetadataGathererCapability>())
            {
                var member = nameof(IMetadataGathererCapability.SourceId);
                try
                {
                    _ = gatherer.SourceId;
                    member = nameof(IMetadataGathererCapability.GatheringPriority);
                    _ = gatherer.GatheringPriority;
                    member = "assembly metadata";
                    providers.Add(new MediaProvider(plugin.Id, plugin.Version.ToString(), gatherer));
                }
                catch (Exception exception)
                {
                    PluginFailure.Publish(gatherer.GetType(), "media-settings", exception,
                        plugin.Id, $"Could not read {member} during metadata registration.");
                }
            }
        }

        return providers;
    }

    private static (IReadOnlyDictionary<string, Type> Item, IReadOnlyDictionary<string, Type> Catalog)
        ReadCatalogPropertyModels(IEnumerable<DiscoveredPlugin> plugins)
    {
        var itemModels = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var catalogModels = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        foreach (var plugin in plugins)
        {
            foreach (var provider in plugin.Capabilities.OfType<ICatalogPropertyModelProviderCapability>())
            {
                foreach (var (key, type) in provider.ItemPropertyModels)
                {
                    itemModels.TryAdd(key, type);
                }

                foreach (var (key, type) in provider.CatalogPropertyModels)
                {
                    catalogModels.TryAdd(key, type);
                }
            }
        }

        return (itemModels.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            catalogModels.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    internal static void RegisterTranslationResolver(IRegistrator registrator, LocalizationService localizer) =>
        registrator.RegisterInstance<PluginTranslationResolver>(
            namespaceName =>
            {
                var scope = localizer.ForNamespace(namespaceName);
                return (key => scope.Get(key), (key, arguments) => scope.Format(key, arguments));
            }, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

    internal static void RegisterCapabilities(IRegistrator registrator, DiscoveredPlugin plugin)
    {
        foreach (var capability in plugin.Capabilities)
        {
            RegisterCapability(registrator, capability.GetType(), capability);

            foreach (var interfaceType in capability.GetType()
                         .GetInterfaces()
                         .Where(static type => type != typeof(IPluginCapability))
                         .Where(static type => typeof(IPluginCapability).IsAssignableFrom(type)))
            {
                RegisterCapability(registrator, interfaceType, capability);
            }
        }
    }

    private static void RegisterCapability(IRegistrator registrator, Type serviceType, IPluginCapability capability)
    {
        registrator.RegisterInstance(serviceType, capability,
            ifAlreadyRegistered: IfAlreadyRegistered.AppendNewImplementation);
        registrator.RegisterInstance(serviceType, capability, serviceKey: serviceType,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    public static void RegisterServices(IRegistrator registrator, IReadOnlyList<DiscoveredPlugin> plugins)
    {
        var catalogPropertyModels = ReadCatalogPropertyModels(plugins);
        CatalogPropertyModelRegistry.SetPluginModels(catalogPropertyModels.Item, catalogPropertyModels.Catalog);
        registrator.RegisterInstance<IReadOnlyCollection<DiscoveredPlugin>>(plugins,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterInstance<IReadOnlyDictionary<string, DiscoveredPlugin>>(
            plugins
                .Where(static plugin => plugin is not null && !string.IsNullOrWhiteSpace(plugin.Id))
                .ToDictionary(static plugin => plugin.Id, StringComparer.OrdinalIgnoreCase),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        foreach (var plugin in plugins.Where(static plugin => plugin is not null))
        {
            RegisterCapabilities(registrator, plugin);
        }

        // Defer capability reads until a manager is resolved.
        var metadataProviders = new Lazy<IReadOnlyList<MediaProvider>>(() =>
            ReadMetadataProviders(plugins.Where(static plugin => plugin is not null)));
        registrator.RegisterDelegate<MediaExtensionManager>(resolver => new MediaExtensionManager(
                metadataProviders.Value,
                logger: resolver.Resolve<ILogger<MediaExtensionManager>>(IfUnresolved.ReturnDefault),
                metadataQueue: ProcessMetadataQueue,
                resolveSuggestions: () => resolver.Resolve<IEnumerable<IMetadataSuggestionsCapability>>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<IndexWorkItemSequence>(resolver => new IndexWorkItemSequence(
                resolver.Resolve<MediaExtensionManager>(),
                metadataProviders.Value.Select(static provider => (IMetadataGathererCapability)provider.Capability)),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Aggregate enabled filter plugins.
        registrator.RegisterInstance(new ContentFilterExtensionManager(plugins.SelectMany(plugin =>
            plugin.Capabilities.OfType<IContentFilterCapability>())),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Catalog feature contributions (decorations, columns, search fields, toolbars and tabs) aggregate over
        // enabled plugins. The manager is domain-neutral: no specific feature is referenced.
        registrator.RegisterDelegate<CatalogFeatureExtensionManager>(resolver =>
        {
            var translate = resolver.Resolve<PluginMenuExceptionTranslator>(IfUnresolved.ReturnDefault);
            return new CatalogFeatureExtensionManager(plugins.SelectMany(plugin => plugin.Capabilities),
                resolver.Resolve<ILogger<CatalogFeatureExtensionManager>>(IfUnresolved.ReturnDefault),
                translate is null ? null : (capability, exception) => translate(
                    plugins.FirstOrDefault(plugin => plugin.Capabilities.Any(candidate => ReferenceEquals(candidate, capability)))?.Id,
                    exception));
        }, Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<MediaRootMetadataProvider>(resolver => new MediaRootMetadataProvider(
                resolver.Resolve<MediaExtensionManager>(), resolver.Resolve<IndexWorkItemSequence>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IMediaRootMetadataProvider>(
            resolver => resolver.Resolve<MediaRootMetadataProvider>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<FileFormatManager>(resolver => new FileFormatManager(
                resolver.Resolve<IEnumerable<IFileReaderCapability>>()
                    .Concat<IPluginCapability>(resolver.Resolve<IEnumerable<IFileWriterCapability>>())
                    .Distinct<IPluginCapability>(ReferenceEqualityComparer.Instance),
                resolver.Resolve<ILogger<FileFormatManager>>(IfUnresolved.ReturnDefault),
                plugins.SelectMany(plugin => plugin.Capabilities.OfType<IHasSecretProperties>()),
                resolvePluginId: capability => plugins.FirstOrDefault(plugin =>
                    plugin.Capabilities.Any(candidate => ReferenceEquals(candidate, capability)))?.Id),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<ModalExtensionManager>(resolver => new ModalExtensionManager(
            plugins.SelectMany(plugin => plugin.Capabilities.OfType<IModalPluginCapability>()),
            resolver.Resolve<ILogger<ModalExtensionManager>>(IfUnresolved.ReturnDefault)),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<MenuExtensionManager>(resolver =>
        {
            var translate = resolver.Resolve<PluginMenuExceptionTranslator>(IfUnresolved.ReturnDefault);
            return new MenuExtensionManager(
                resolver.Resolve<IEnumerable<IMenuPluginCapability>>(),
                resolver.Resolve<ILogger<MenuExtensionManager>>(IfUnresolved.ReturnDefault),
                translate is null ? null : (capability, exception) => translate(
                    plugins.FirstOrDefault(plugin => plugin.Capabilities.Any(candidate => ReferenceEquals(candidate, capability)))?.Id,
                    exception));
        }, Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }
}

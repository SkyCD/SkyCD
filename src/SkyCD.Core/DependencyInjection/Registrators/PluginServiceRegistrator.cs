using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Core.Versioning;
using SkyCD.Core.Storage;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Plugin.Runtime.Marketplace.Services;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Repository;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.ContentFiltering;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Activation;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Core.OAuth;
using SkyCD.SDK.OAuth;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Ui;

namespace SkyCD.Core.DependencyInjection.Registrators;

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
        registrator.RegisterDelegate<DiscoveredPluginFactory>(static resolver =>
            new DiscoveredPluginFactory(
                () => resolver.Resolve<IPluginIconResolver>(IfUnresolved.ReturnDefault)
                    ?? DiscoveredPluginFactory.HeadlessIconResolver,
                resolver.Resolve<HostVersionProvider>().Current,
                resolver.Resolve<INetworkAvailability>(IfUnresolved.ReturnDefault),
                pluginId => resolver.Resolve<OAuthService>().ForPlugin(pluginId),
                resolveDataStorage: pluginId => resolver.Resolve<AppPluginStorageApiFactory>().ForPlugin(pluginId),
                resolveTranslations: namespaceName => resolver
                    .Resolve<PluginTranslationResolver>(IfUnresolved.ReturnDefault)?.Invoke(namespaceName),
                loggerFactory: resolver.Resolve<ILoggerFactory>(IfUnresolved.ReturnDefault),
                resolveUserConfigurationService: resolver.Resolve<UserConfigurationServiceResolver>(IfUnresolved.ReturnDefault),
                resolveCatalogServiceProvider: () => resolver.Resolve<PluginCatalogServiceResolver>(IfUnresolved.ReturnDefault),
                resolveFileFormatServiceProvider: () => resolver.Resolve<IFileFormatService>(IfUnresolved.ReturnDefault)),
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
                resolver.Resolve<ILogger<PluginInstallService>>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IPluginInstallStateSource>(
            resolver => (IPluginInstallStateSource)resolver.Resolve<IPluginPackageInstaller>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IPluginPackageUninstaller>(
            resolver => (IPluginPackageUninstaller)resolver.Resolve<IPluginPackageInstaller>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.Register<PluginRepositorySourceStore>(Reuse.Singleton,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<PluginCatalog>(static resolver => new PluginCatalog(
                new PluginCatalogOptions { HostVersion = resolver.Resolve<HostVersionProvider>().Current },
                resolver.Resolve<PluginRepositorySourceStore>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.Register<PluginManager>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<PluginActivationService>(Reuse.Singleton,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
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

    /// <summary>
    /// Gives every enabled consumer the service container of the provider plugin its contract names. Each
    /// container resolves only that plugin's registrations; the caller disposes them when the plugin set
    /// is replaced, so the previous discovery's instances can unload.
    /// </summary>
    public static IReadOnlyList<IContainer> InitializeRequiredPluginConsumers(IReadOnlyList<DiscoveredPlugin> plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var containers = new Dictionary<string, IContainer>(StringComparer.OrdinalIgnoreCase);

        foreach (var plugin in plugins.Where(static plugin => plugin is not null))
        {
            var container = new Container();
            plugin.RegisterPluginServices(container);
            RegisterNamedServices(container, plugin.Capabilities);
            containers[plugin.Id] = container;
        }

        foreach (var plugin in plugins.Where(static plugin => plugin is not null))
        {
            foreach (var consumer in plugin.Capabilities.OfType<IRequiredPluginConsumer>())
            {
                IContainer? provider = null;
                if (!string.Equals(plugin.Id, consumer.ProviderId, StringComparison.OrdinalIgnoreCase))
                {
                    containers.TryGetValue(consumer.ProviderId, out provider);
                }

                consumer.InitializeRequiredPlugin(provider is null ? null : new PluginServiceContainer(provider));
            }
        }

        return containers.Values.ToArray();
    }

    private static void RegisterNamedServices(IRegistrator container, IEnumerable<IPluginCapability> capabilities)
    {
        foreach (var capability in capabilities)
        {
            var capabilityType = capability.GetType();
            foreach (var service in capabilityType.GetCustomAttributes<NamedServiceAttribute>())
            {
                if (string.IsNullOrWhiteSpace(service.Key) ||
                    string.IsNullOrWhiteSpace(service.MethodName) ||
                    service.DelegateType is not { ContainsGenericParameters: false } delegateType ||
                    !delegateType.IsSubclassOf(typeof(MulticastDelegate)))
                {
                    continue;
                }

                foreach (var method in capabilityType.GetMember(service.MethodName, MemberTypes.Method,
                             BindingFlags.Instance | BindingFlags.Public).OfType<MethodInfo>())
                {
                    if (!method.ContainsGenericParameters &&
                        Delegate.CreateDelegate(delegateType, capability, method, throwOnBindFailure: false) is { } handler)
                    {
                        container.RegisterInstance(delegateType, handler, serviceKey: service.Key,
                            ifAlreadyRegistered: IfAlreadyRegistered.Keep);
                        break;
                    }
                }
            }
        }
    }

    private sealed class PluginServiceContainer(IContainer container) : IPluginServiceContainer
    {
        public TService? GetService<TService>()
            where TService : class =>
            container.Resolve<TService>(IfUnresolved.ReturnDefault);

        public TService? GetService<TService>(string key)
            where TService : class =>
            container.Resolve<TService>(serviceKey: key, ifUnresolved: IfUnresolved.ReturnDefault);
    }

    private static IReadOnlyList<OnlineMetadataProvider> ReadMetadataProviders(IEnumerable<DiscoveredPlugin> plugins)
    {
        var providers = new List<OnlineMetadataProvider>();
        foreach (var plugin in plugins)
        {
            foreach (var gatherer in plugin.Capabilities.OfType<IMetadataGatherer>())
            {
                var member = nameof(IMetadataGatherer.SourceId);
                try
                {
                    _ = gatherer.SourceId;
                    member = nameof(IMetadataGatherer.GatheringPriority);
                    _ = gatherer.GatheringPriority;
                    member = nameof(IMetadataGatherer.KnownHosts);
                    _ = gatherer.KnownHosts;
                    member = "assembly metadata";
                    providers.Add(new OnlineMetadataProvider(plugin.Id, plugin.Version.ToString(), gatherer));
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

    public static void RegisterServices(IRegistrator registrator, IReadOnlyList<DiscoveredPlugin> plugins, OAuthService oauthService,
        PluginConfigurationStore? configurationStore = null)
    {
        foreach (var plugin in plugins.Where(static plugin => plugin is not null))
        {
            foreach (var client in plugin.Capabilities.OfType<IOAuthClient>())
            {
                try { client.InitializeOAuth(oauthService.ForPlugin(plugin.Id)); }
                catch (Exception exception) { PluginFailure.Publish(client.GetType(), "plugin", exception); }
            }
        }

        registrator.RegisterInstance<IReadOnlyCollection<DiscoveredPlugin>>(plugins,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterInstance<IReadOnlyDictionary<string, DiscoveredPlugin>>(
            plugins
                .Where(static plugin => plugin is not null && !string.IsNullOrWhiteSpace(plugin.Id))
                .ToDictionary(static plugin => plugin.Id, StringComparer.OrdinalIgnoreCase),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        var discoveredPlugins = new DiscoveredPluginCollection();
        discoveredPlugins.AddRange(plugins.Where(static plugin => plugin is not null));
        discoveredPlugins.RegisterPluginServices(registrator);

        // Defer capability reads until a manager is resolved, after the host has initialized plugin consumers.
        var metadataProviders = new Lazy<IReadOnlyList<OnlineMetadataProvider>>(() =>
            ReadMetadataProviders(plugins.Where(static plugin => plugin is not null)));
        var registeredGatherers = new Lazy<HashSet<IPluginCapability>>(() => metadataProviders.Value
            .Select(static provider => (IPluginCapability)provider.Capability)
            .ToHashSet<IPluginCapability>(ReferenceEqualityComparer.Instance));

        registrator.RegisterDelegate<MediaExtensionManager>(resolver => new MediaExtensionManager(
                plugins.SelectMany(plugin => plugin.Capabilities
                    .Where(capability => capability is not IMetadataGatherer || registeredGatherers.Value.Contains(capability))
                    .Select(capability => new MediaProvider(plugin.Id, plugin.Version.ToString(), capability))),
                settingsSource: configurationStore is null ? null : configurationStore.GetSettings,
                logger: resolver.Resolve<ILogger<MediaExtensionManager>>(IfUnresolved.ReturnDefault),
                metadataQueue: ProcessMetadataQueue),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<IndexWorkItemSequence>(resolver => new IndexWorkItemSequence(
                resolver.Resolve<MediaExtensionManager>(),
                metadataProviders.Value.Select(static provider => provider.Capability)),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterInstance(new DescriptionExtensionManager(plugins.SelectMany(plugin =>
                plugin.Capabilities.OfType<IDescriptionGeneratorCapability>()),
            capability => plugins.FirstOrDefault(plugin =>
                plugin.Capabilities.Any(candidate => ReferenceEquals(candidate, capability)))?.Id),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Aggregate enabled filter plugins.
        registrator.RegisterInstance(new ContentFilterExtensionManager(plugins.SelectMany(plugin =>
            plugin.Capabilities.OfType<IContentFilterCapability>())),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Online metadata sources are aggregated host-side so a description generator consumes facts without
        // owning site parsing; only enabled plugins reach this list, which is what makes each source disable-able.
        registrator.RegisterDelegate<OnlineMetadataExtensionManager>(resolver => new OnlineMetadataExtensionManager(
                metadataProviders.Value,
                resolver.Resolve<ILogger<OnlineMetadataExtensionManager>>(IfUnresolved.ReturnDefault), ProcessMetadataQueue),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Catalog feature contributions (decorations, columns, search fields, entry commands) and post-import
        // hooks aggregate over enabled plugins. The managers are domain-neutral: no specific feature is referenced.
        registrator.RegisterInstance(new CatalogFeatureExtensionManager(plugins.SelectMany(plugin =>
            plugin.Capabilities.OfType<ICatalogFeaturePluginCapability>())),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterInstance(new CatalogImportExtensionManager(plugins.SelectMany(plugin =>
            plugin.Capabilities.OfType<ICatalogImportPluginCapability>())),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        // Capture-time settings are read from the configuration store so a persisted change applies to the
        // next scan without restarting the host. Every medium (volume, optical disc) runs through one seam.
        registrator.RegisterDelegate<MediaTargetExtensionManager>(resolver => new MediaTargetExtensionManager(
                metadataProviders.Value.Select(static provider => new MediaTargetProvider(
                    provider.PluginId, provider.PluginVersion, provider.Capability)),
                resolver.Resolve<PluginConfigurationStore>().GetSettings, ProcessMetadataQueue,
                resolver.Resolve<IndexWorkItemSequence>()),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<IMediaTargetMetadataProvider>(
            resolver => resolver.Resolve<MediaTargetExtensionManager>(),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);

        registrator.RegisterDelegate<FileFormatManager>(resolver => new FileFormatManager(
                resolver.Resolve<IEnumerable<IFileReader>>()
                    .Concat<IPluginCapability>(resolver.Resolve<IEnumerable<IFileWriter>>())
                    .Distinct<IPluginCapability>(ReferenceEqualityComparer.Instance),
                resolver.Resolve<ILogger<FileFormatManager>>(IfUnresolved.ReturnDefault),
                plugins.SelectMany(plugin => plugin.Capabilities.OfType<IHasSecretProperties>()),
                resolvePluginId: capability => plugins.FirstOrDefault(plugin =>
                    plugin.Capabilities.Any(candidate => ReferenceEquals(candidate, capability)))?.Id),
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

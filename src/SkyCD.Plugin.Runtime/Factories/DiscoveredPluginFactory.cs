using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.MimeTypes;

using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.UI.Menu;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.SDK.ArtificialIntelligence;
using SkyCD.SDK.Console;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileSystem.Temporary;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Networking;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.StatusBar;
using SkyCD.SDK.UI.Exceptions;
using SkyCD.SDK.Attributes;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Hosting;
using PackageAssemblyAttributes = SkyCD.Runtime.PluginMarketplace.Installation.PluginAssemblyAttributes;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Plugin.Runtime.Factories;

public sealed class DiscoveredPluginFactory
{
    public static IPluginIconResolver HeadlessIconResolver { get; } = new HeadlessResolver();

    public static IUserInterfaceService HeadlessUserInterfaceService { get; } = new HeadlessUiService();

    private static readonly ConstructorService[] ConstructorServices =
    [
        new(typeof(IEncryptedPropertyService), (_, _) => () => EncryptedPropertyService.Instance),
        new(typeof(ITemporaryFileService), (_, _) => () => PluginTemporaryFileService.Instance),
        new(typeof(SkyCD.Runtime.Environments.Management.IRuntimeManager), (factory, plugin) =>
            BindPluginService(factory.resolveRuntimeService, plugin.Id)),
        new(typeof(IPluginIconResolver), (factory, _) => factory.resolveIconResolver),
        new(typeof(IArtifactIntelligentService), (factory, _) => () => factory.aiServices),
        new(typeof(IHttpClientService), (factory, _) => () => factory.httpClient.Value),
        new(typeof(INetworkAvailability), (factory, _) => () => factory.networkAvailability),
        new(typeof(IPluginDatabaseService), (factory, id) => BindPluginService(factory.resolveDataStorage, id.Id)),
        new(typeof(ILogger), (factory, plugin) => BindPluginService(factory.CreatePluginLogger, plugin.Id)),
        new(typeof(IActionLogCollection), (factory, _) => factory.resolveActionLogCollection is { } resolve
            ? () => resolve()
            : null),
        new(typeof(IMimeTypeCollection), (factory, _) => factory.resolveMimeTypeCollection is { } resolve
            ? () => resolve()
            : null),
        new(typeof(ICatalogCollection), (factory, plugin) =>
            BindPluginService(factory.GetCatalogCollectionResolver(), plugin.Id)),
        new(typeof(IUserInterfaceService), (factory, plugin) =>
            BindPluginService(factory.resolveUserInterfaceService.Invoke, plugin.Id)),
        new(typeof(IConsoleCommandService), (factory, _) => factory.resolveCliCommandService?.Invoke() is { } commands
            ? () => commands
            : null),
        new(typeof(IFileFormatService), (factory, _) => factory.resolveFileFormatServiceProvider?.Invoke() is { } formats
            ? () => formats
            : factory.resolveFileFormatService)
    ];

    internal static bool SupportsMetadataConstructor(Type capabilityType) =>
        GetCapabilityConstructor(capabilityType, parameter =>
            IsContract(parameter.ParameterType, typeof(ITranslationService)) ||
            IsContract(parameter.ParameterType, typeof(IPluginServiceContainer)) ||
            IsSatisfiableContract(parameter) ||
            (parameter.ParameterType.Assembly == capabilityType.Assembly && IsBackgroundTaskType(parameter.ParameterType)) ||
            ConstructorServices.Any(service => IsContract(parameter.ParameterType, service.Contract))) is not null;

    internal static bool IsBackgroundTaskType(Type type) =>
        type.IsClass && type.IsVisible && !type.IsAbstract && !type.ContainsGenericParameters &&
        type.GetInterfaces().Any(contract => IsContract(contract, typeof(IBackgroundTask))) &&
        !type.GetInterfaces().Any(contract => IsContract(contract, typeof(IPluginCapability)));

    private static bool IsContract(Type type, Type contract) =>
        type.FullName == contract.FullName &&
        type.Assembly.GetName().Name == contract.Assembly.GetName().Name;

    /// <summary>
    /// An optional constructor parameter that names a host service activates even when this host does not
    /// register that service; the capability receives the parameter default instead. A required parameter
    /// still drops the capability, so a plugin never half-activates on a host that cannot serve it.
    /// </summary>
    private static bool IsSatisfiableContract(ParameterInfo parameter) =>
        parameter.IsOptional &&
        ConstructorServices.Any(service => IsContract(parameter.ParameterType, service.Contract));

    private static ConstructorInfo? GetCapabilityConstructor(Type capabilityType, Func<ParameterInfo, bool> supportsService)
    {
        var constructors = capabilityType.GetConstructors();
        if (!capabilityType.GetInterfaces().Any(contract => IsContract(contract, typeof(IMetadataGathererCapability))))
            return constructors is [var constructor] && constructor.GetParameters().All(supportsService)
                ? constructor
                : null;

        // Keep the existing host-service constructor when one is available. Some published gatherers
        // instead take optional parser options alongside host services and use their declared defaults.
        var supported = constructors.Where(constructor => constructor.GetParameters().All(supportsService)).ToArray();
        if (supported.Length == 0)
        {
            supported = constructors.Where(constructor => constructor.GetParameters().All(parameter =>
                supportsService(parameter) || (parameter.IsOptional && parameter.HasDefaultValue))).ToArray();
        }

        return supported is [var gathererConstructor] ? gathererConstructor : null;
    }

    private sealed record PluginIdentity(string Id, string? AssemblyName);

    private sealed record ConstructorService(Type Contract,
        Func<DiscoveredPluginFactory, PluginIdentity, Func<object>?> Bind);

    private static Func<object>? BindPluginService<TService>(Func<string, TService>? resolve, string pluginId)
        where TService : class
    {
        if (resolve is null)
        {
            return null;
        }

        var service = new Lazy<TService>(() => resolve(pluginId));
        return () => service.Value;
    }

    private readonly Func<IConsoleCommandService?>? resolveCliCommandService;
    private readonly Func<IMimeTypeCollection>? resolveMimeTypeCollection;
    private readonly Func<IActionLogCollection>? resolveActionLogCollection;
    private readonly Func<string, SkyCD.Runtime.Environments.Management.IRuntimeManager> resolveRuntimeService;
    private readonly Func<IPluginIconResolver> resolveIconResolver;
    private readonly Lazy<IHttpClientService> httpClient;
    private readonly INetworkAvailability networkAvailability;
    private readonly Func<string, IPluginDatabaseService>? resolveDataStorage;
    private readonly PluginTranslationResolver? resolveTranslations;
    private readonly Func<string, ICatalogCollection>? resolveCatalogCollection;

    private readonly ILoggerFactory loggerFactory;
    private readonly Func<IFileFormatService>? resolveFileFormatService;
    private readonly Func<PluginCatalogCollectionResolver?>? resolveCatalogCollectionProvider;
    private readonly Func<IFileFormatService?>? resolveFileFormatServiceProvider;
    private readonly UserInterfaceServiceResolver resolveUserInterfaceService;

    private ILogger CreatePluginLogger(string pluginId) =>
        loggerFactory.CreateLogger($"SkyCD.Plugins.{pluginId}");

    private readonly PluginAIServices aiServices;
    private readonly PluginAutomaticTranslationServices automaticTranslations;
    private volatile DiscoveredPlugin[] enabledPlugins = [];

    internal void UpdateEnabledPlugins(DiscoveredPlugin[] plugins)
    {
        foreach (var plugin in plugins)
        {
            plugin.DependencyServices?.BindProviders(plugin.Id, plugin.RequiredPluginIds, plugins);
        }

        enabledPlugins = plugins;
    }

    public DiscoveredPluginFactory(
        Func<IPluginIconResolver>? resolveIconResolver = null,
        Version? hostVersion = null,
        INetworkAvailability? networkAvailability = null,
        Func<IHttpClientService>? resolveHttpClient = null,
        Func<string, IPluginDatabaseService>? resolveDataStorage = null,
        PluginTranslationResolver? resolveTranslations = null,
        ILoggerFactory? loggerFactory = null,
        PluginCatalogCollectionResolver? resolveCatalogCollection = null,
        Func<IFileFormatService>? resolveFileFormatService = null,
        UserInterfaceServiceResolver? resolveUserInterfaceService = null,
        Func<PluginCatalogCollectionResolver?>? resolveCatalogCollectionProvider = null,
        Func<IFileFormatService?>? resolveFileFormatServiceProvider = null,
        Func<string, SkyCD.Runtime.Environments.Management.IRuntimeManager>? resolveRuntimeService = null,
        Func<IConsoleCommandService?>? resolveCliCommandService = null,
        Func<IMimeTypeCollection>? resolveMimeTypeCollection = null,
        Func<IActionLogCollection>? resolveActionLogCollection = null)
    {
        this.resolveCliCommandService = resolveCliCommandService;
        this.resolveMimeTypeCollection = resolveMimeTypeCollection;
        this.resolveActionLogCollection = resolveActionLogCollection;
        this.resolveRuntimeService = resolveRuntimeService ?? ExternalRuntimes.ExternalRuntimeService.Instance.ForPlugin;
        this.resolveIconResolver = resolveIconResolver ?? (() => HeadlessIconResolver);
        this.resolveDataStorage = resolveDataStorage;
        this.resolveTranslations = resolveTranslations;
        this.loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        aiServices = new PluginAIServices(() => enabledPlugins, this.loggerFactory.CreateLogger<PluginAIServices>());
        automaticTranslations = new PluginAutomaticTranslationServices(() => enabledPlugins,
            this.loggerFactory.CreateLogger<PluginAutomaticTranslationServices>());
        this.resolveCatalogCollection = resolveCatalogCollection is null ? null : resolveCatalogCollection.Invoke;
        this.resolveFileFormatService = resolveFileFormatService;
        this.resolveCatalogCollectionProvider = resolveCatalogCollectionProvider;
        this.resolveFileFormatServiceProvider = resolveFileFormatServiceProvider;
        this.resolveUserInterfaceService = resolveUserInterfaceService ?? (_ => HeadlessUserInterfaceService);
        this.networkAvailability = networkAvailability ?? PlatformNetworkAvailability.Instance;
        httpClient = new Lazy<IHttpClientService>(resolveHttpClient ?? (() => SharedHttpClient.Create(
            hostVersion ?? Assembly.GetEntryAssembly()?.GetName().Version
            ?? throw new InvalidOperationException("The host assembly version is unavailable."),
            this.networkAvailability)));
    }

    private Func<string, ICatalogCollection>? GetCatalogCollectionResolver() =>
        resolveCatalogCollectionProvider?.Invoke() is { } resolver ? resolver.Invoke : resolveCatalogCollection;

    public DiscoveredPlugin BuildFromAssembly(Assembly assembly)
    {
        var metadata = ResolveAssemblyMetadata(assembly)
                       ?? throw new PluginAssemblyIdentityException(assembly.FullName ??
                                                                    assembly.GetName().Name ?? "unknown");

        var translationCatalogs = new List<EmbeddedTranslationCatalog>();
        var namedServices = new Dictionary<string, object>(StringComparer.Ordinal);
        var backgroundTasks = new Dictionary<Type, IBackgroundTask>();
        var dependencyServices = new DependencyPluginServiceContainer();
        var capabilities = DiscoverCapabilitiesFromAssembly(assembly, metadata.Id, translationCatalogs, namedServices,
            backgroundTasks, dependencyServices);
        if (capabilities.Count == 0 && namedServices.Count == 0 && backgroundTasks.Count == 0)
        {
            throw new PluginAssemblyCapabilitiesMissingException(assembly.FullName ??
                                                                 assembly.GetName().Name ?? "unknown");
        }

        return new DiscoveredPlugin
        {
            Id = metadata.Id,
            Name = metadata.Name,
            Author = string.IsNullOrWhiteSpace(metadata.AuthorName)
                ? null
                : new PluginAuthorDocument { Name = metadata.AuthorName, Url = metadata.AuthorUrl },
            ProjectUrl = metadata.ProjectUrl,
            Version = metadata.Version,
            MinHostVersion = metadata.MinHostVersion,
            MaxHostVersion = metadata.MaxHostVersion,
            Description = metadata.Description,
            PrimaryExtension = ResolvePrimaryExtension(capabilities),
            Icon = PluginIconResolver.Resolve(assembly),
            IconFrames = PluginIconResolver.ReadFrames(assembly),
            FileName = metadata.FileName,
            AssemblyLocation = assembly.Location,
            RequiredPluginIds = assembly.GetCustomAttributes<RequiredPluginAttribute>()
                .Select(attribute => attribute.PluginId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            ReplacedPluginIds = ReadReplacedPluginIds(assembly),
            Capabilities = capabilities,
            BackgroundTasks = backgroundTasks.Values.ToArray(),
            NamedServices = namedServices,
            DependencyServices = dependencyServices,
            TranslationCatalogs = translationCatalogs.ToArray()
        };
    }

    private static IReadOnlyList<string> ReadReplacedPluginIds(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, PluginReplacementPolicy.ReplacesMetadataKey,
                StringComparison.Ordinal))?.Value?
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

    private static string? ResolvePrimaryExtension(IReadOnlyList<IPluginCapability> capabilities)
    {
        foreach (var capability in capabilities)
        {
            var extension = capability switch
            {
                IFileReaderCapability reader => TryResolveFirstExtension(() => reader.SupportedFormat.Extensions),
                IFileWriterCapability writer => TryResolveFirstExtension(() => writer.SupportedFormat.Extensions),
                _ => null
            };
            if (extension is not null)
            {
                return extension;
            }
        }

        return null;
    }

    private static string? TryResolveFirstExtension(Func<IEnumerable<string>> extensionsProvider)
    {
        try
        {
            foreach (var candidate in extensionsProvider())
            {
                var normalized = NormalizeExtension(candidate);
                if (normalized is not null)
                {
                    return normalized;
                }
            }
        }
        catch
        {
            // A capability that cannot describe itself simply has no usable icon.
        }

        return null;
    }

    private static string? NormalizeExtension(string? value)
    {
        var candidate = value?.Trim().TrimStart('.');
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        var lastDot = candidate.LastIndexOf('.');
        if (lastDot >= 0)
        {
            candidate = candidate[(lastDot + 1)..];
        }

        return string.IsNullOrWhiteSpace(candidate) ? null : candidate.ToLowerInvariant();
    }

    private IReadOnlyList<IPluginCapability> DiscoverCapabilitiesFromAssembly(Assembly assembly, string pluginId,
        List<EmbeddedTranslationCatalog> translationCatalogs, Dictionary<string, object> namedServices,
        Dictionary<Type, IBackgroundTask> backgroundTasks, IPluginServiceContainer dependencyServices)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (Exception exception)
        {
            throw new PluginAssemblyInspectionException(assembly.FullName ?? assembly.GetName().Name ?? "unknown",
                exception);
        }

        var services = new Dictionary<Type, Func<object>>
        {
            [typeof(IPluginServiceContainer)] = () => dependencyServices
        };
        var identity = new PluginIdentity(pluginId, assembly.GetName().Name);
        foreach (var service in ConstructorServices)
        {
            if (service.Bind(this, identity) is { } resolve)
            {
                services.Add(service.Contract, resolve);
            }
        }
        var translationNamespace = TranslationNamespace.FromAssemblyName(identity.AssemblyName, pluginId);
        var orderedTypes = types.OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        foreach (var type in orderedTypes.Where(IsBackgroundTaskType))
        {
            try
            {
                if (CreateInstance(type, allowTaskDependencies: false, out var registry) is IBackgroundTask task)
                {
                    backgroundTasks.Add(type, task);
                    translationCatalogs.AddRange(registry.Catalogs);
                }
            }
            catch
            {
                // A failed task constructor must not prevent discovery of other plugin contributions.
            }
        }

        return orderedTypes
            .Where(type => !type.IsAbstract && !type.ContainsGenericParameters &&
                           !typeof(IBackgroundTask).IsAssignableFrom(type) &&
                           (typeof(IPluginCapability).IsAssignableFrom(type) ||
                            (type.IsClass && type.IsDefined(typeof(NamedServiceAttribute), inherit: false))))
            .Select(type =>
            {
                try
                {
                    var instance = CreateInstance(type, allowTaskDependencies: true, out var registry);
                    if (instance is null)
                    {
                        return null;
                    }

                    var capability = instance as IPluginCapability;
                    if (capability is not null && !IsInspectable(capability))
                    {
                        capability = null;
                    }

                    var hasNamedService = false;
                    foreach (var attribute in type.GetCustomAttributes<NamedServiceAttribute>())
                    {
                        if (!string.IsNullOrWhiteSpace(attribute.Key))
                        {
                            hasNamedService |= namedServices.TryAdd(attribute.Key, instance);
                        }
                    }

                    if (capability is not null || hasNamedService)
                    {
                        translationCatalogs.AddRange(registry.Catalogs);
                    }

                    return capability;
                }
                catch
                {
                    return null;
                }
            })
            .Where(static capability => capability is not null)
            .Select(static capability => capability!)
            .DistinctBy(static capability => capability.GetType())
            .ToList();

        object? CreateInstance(Type type, bool allowTaskDependencies, out PluginTranslationService registry)
        {
            registry = new PluginTranslationService(
                () => resolveTranslations?.Invoke(translationNamespace), automaticTranslations);
            var constructor = GetCapabilityConstructor(type, parameter =>
                parameter.ParameterType == typeof(ITranslationService) ||
                services.ContainsKey(parameter.ParameterType) ||
                (allowTaskDependencies && backgroundTasks.ContainsKey(parameter.ParameterType)) ||
                IsSatisfiableContract(parameter));
            if (constructor is null)
            {
                return null;
            }

            var translations = registry;
            return constructor.Invoke(constructor.GetParameters().Select(parameter =>
                parameter.ParameterType == typeof(ITranslationService)
                    ? translations
                    : services.TryGetValue(parameter.ParameterType, out var resolve)
                        ? resolve()
                        : allowTaskDependencies && backgroundTasks.TryGetValue(parameter.ParameterType, out var task)
                            ? task
                            : parameter.DefaultValue).ToArray());
        }
    }

    private sealed class HeadlessUiService : IUserInterfaceService
    {
        public Task NotifyAsync(string message, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public IReadOnlyList<IDetailsColumn> AvailableDetailsColumns => [];

        public IDisposable ShowStatusMessage(string text) => NoOpStatusBarProgress.Instance;

        public IStatusBarProgress ShowStatusProgressBar(double? maximum = null, string? text = null) => NoOpStatusBarProgress.Instance;

        public IReadOnlyDictionary<string, SkyCD.SDK.UI.Configuration.IPluginConfigurationPage> AvailableConfigurationPages { get; } =
            new Dictionary<string, SkyCD.SDK.UI.Configuration.IPluginConfigurationPage>();

    }

    private sealed class NoOpStatusBarProgress : IStatusBarProgress
    {
        public static NoOpStatusBarProgress Instance { get; } = new();
        public void Report(double value) { }
        public void Dispose() { }
    }

    private sealed class PlatformNetworkAvailability : INetworkAvailability
    {
        private PlatformNetworkAvailability() =>
            NetworkChange.NetworkAvailabilityChanged += (_, _) => ChangedState?.Invoke(this, EventArgs.Empty);

        public static PlatformNetworkAvailability Instance { get; } = new();

        public bool IsOnline => NetworkInterface.GetIsNetworkAvailable();

        public event EventHandler? ChangedState;
    }

    /// <summary>
    /// Rejects capabilities the host cannot read safely. A plugin compiled against an older abstractions
    /// contract binds lazily, so member access throws <see cref="MissingMethodException"/> only when invoked.
    /// </summary>
    private static bool IsInspectable(IPluginCapability capability)
    {
        try
        {
            if (capability is SkyCD.SDK.UI.Configuration.IPluginConfigurationCapability configuration)
            {
                _ = configuration.ConfigurationPages;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (string Id, string Name, string AuthorName, string? AuthorUrl, string? ProjectUrl, System.Version
        Version, System.Version MinHostVersion, System.Version? MaxHostVersion, string Description, string FileName)?
        ResolveAssemblyMetadata(Assembly assembly)
    {
        var assemblyName = assembly.GetName();
        var assemblySimpleName = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(assemblySimpleName))
        {
            return null;
        }

        var fileBacked = TryReadFileBackedIdentity(assembly);
        var id = fileBacked?.PluginId
            ?? assembly.GetCustomAttribute<PluginIdAttribute>()?.Id
            ?? assemblySimpleName;
        var name = assembly.GetCustomAttribute<AssemblyTitleAttribute>()?.Title ?? assemblySimpleName;
        var authorName = NormalizeAuthor(assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company, name, id);
        var authorUrl = ResolveAuthorUrl(assembly);
        var projectUrl = ResolveProjectUrl(assembly);
        var version = assemblyName.Version ?? new Version(1, 0, 0, 0);
        var minHostVersion = PluginCompatibilityEvaluator.TryParseBound(fileBacked?.MinHostVersion)
            ?? PluginCompatibilityEvaluator.TryParseBound(
                assembly.GetCustomAttribute<MinHostVersionAttribute>()?.Version)
            ?? PluginCompatibilityEvaluator.DefaultMinHostVersion;
        var maxHostVersion = PluginCompatibilityEvaluator.TryParseBound(fileBacked?.MaxHostVersion)
            ?? PluginCompatibilityEvaluator.TryParseBound(
                assembly.GetCustomAttribute<MaxHostVersionAttribute>()?.Version);
        var description = assembly.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? string.Empty;
        var fileName = Path.GetFileName(assembly.Location);
        return (id, name, authorName, authorUrl, projectUrl, version, minHostVersion, maxHostVersion, description,
            fileName);
    }

    /// <summary>
    /// Reads raw identity attributes from the assembly file without touching loaded metadata.
    /// Returns <c>null</c> when the file is missing or unreadable; the caller falls back to reflection.
    /// </summary>
    private static PackageAssemblyAttributes? TryReadFileBackedIdentity(Assembly assembly)
    {
        var location = assembly.Location;
        if (string.IsNullOrWhiteSpace(location) || !File.Exists(location))
        {
            return null;
        }

        try
        {
            return PackageAssemblyAttributes.TryRead(location, PluginRuntimeProfile.Options);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string NormalizeAuthor(string? candidate, string pluginName, string pluginId)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "Unknown author";
        }

        if (string.Equals(candidate, pluginName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate, pluginId, StringComparison.OrdinalIgnoreCase))
        {
            return "Unknown author";
        }

        return candidate;
    }

    private static string? ResolveAuthorUrl(Assembly assembly)
    {
        var attributes = assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        var rawValue =
            attributes.FirstOrDefault(static item =>
                string.Equals(item.Key, "AuthorUrl", StringComparison.OrdinalIgnoreCase))?.Value
            ?? attributes.FirstOrDefault(static item =>
                string.Equals(item.Key, "PluginAuthorUrl", StringComparison.OrdinalIgnoreCase))?.Value;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        return Uri.TryCreate(rawValue, UriKind.Absolute, out _) ? rawValue : null;
    }

    private static string? ResolveProjectUrl(Assembly assembly)
    {
        var attributes = assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        var rawValue =
            attributes.FirstOrDefault(static item =>
                string.Equals(item.Key, "PackageProjectUrl", StringComparison.OrdinalIgnoreCase))?.Value
            ?? attributes.FirstOrDefault(static item =>
                string.Equals(item.Key, "ProjectUrl", StringComparison.OrdinalIgnoreCase))?.Value
            ?? attributes.FirstOrDefault(static item =>
                string.Equals(item.Key, "RepositoryUrl", StringComparison.OrdinalIgnoreCase))?.Value;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        return Uri.TryCreate(rawValue, UriKind.Absolute, out _) ? rawValue : null;
    }
    private sealed class HeadlessResolver : IPluginIconResolver
    {
        public object ResolveEmoji(string emoji) => throw new PluginIconResolutionException(emoji);

        public object ResolveImage(byte[] encodedImage) => throw new PluginIconResolutionException("encoded artwork");
    }

}

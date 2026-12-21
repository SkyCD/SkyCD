using System;
using System.Collections;
using System.Collections.Generic;

using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.Media;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Plugins;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Scanning.Metadata.Gathering;

using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.MimeTypes;
using SkyCD.SDK.ArtificialIntelligence;
using SkyCD.SDK.FileSystem.Temporary;
using SkyCD.SDK.Networking;
using SkyCD.SDK.UI;
using SkyCD.Runtime.PluginMarketplace.Loading;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class DiscoveredPluginFactoryTests
{
    [Fact]
    public void BuildFromAssembly_DiscoversStandaloneTasksAndRejectsHybridClasses()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());

        var task = Assert.IsType<StandaloneTask>(Assert.Single(plugin.BackgroundTasks));
        var capability = Assert.Single(plugin.Capabilities.OfType<TaskOptionsCapability>());
        Assert.Same(task, capability.Task);
        Assert.DoesNotContain(plugin.Capabilities, entry => entry is HybridTask);
    }

    public sealed class StandaloneTask : IBackgroundTask
    {
        public int RescheduleInterval => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TaskOptionsCapability(StandaloneTask task) : IPluginCapability
    {
        public StandaloneTask Task { get; } = task;
    }

    internal sealed class FolderTask : IBackgroundTask
    {
        public int RescheduleInterval => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    public sealed class HybridTask : IBackgroundTask, IPluginCapability
    {
        public int RescheduleInterval => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public void FactoryCreatedBeforeHostRegistrationDiscoversCapabilitiesUsingCatalogAndFormats()
    {
        using var container = new Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);
        new PluginServiceRegistrator().RegisterServices(container);
        var factory = container.Resolve<DiscoveredPluginFactory>();
        var beforeRegistration = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Empty(beforeRegistration.Capabilities.OfType<FileFormatServiceCapability>());
        Assert.Null(Assert.Single(beforeRegistration.Capabilities.OfType<OptionalCatalogServiceCapability>()).Catalog);
        var headlessUi = Assert.Single(beforeRegistration.Capabilities.OfType<UserInterfaceCapability>()).UserInterface;
        Assert.Empty(headlessUi.AvailableDetailsColumns);
        using var message = headlessUi.ShowStatusMessage("Starting");
        using var progress = headlessUi.ShowStatusProgressBar(10);
        progress.Report(5);
        var userInterface = SkyCD.TestSupport.TestUserInterfaceService.Instance;
        container.RegisterInstance<UserInterfaceServiceResolver>(_ => userInterface);
        var catalog = new StubCatalogCollection();
        var formats = new StubFileFormatService();
        container.RegisterInstance<PluginCatalogCollectionResolver>(_ => catalog);
        container.RegisterInstance<IFileFormatService>(formats);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        var capability = Assert.Single(plugin.Capabilities.OfType<FileFormatServiceCapability>());
        Assert.Same(catalog, capability.Catalog);
        Assert.Same(formats, capability.FileFormats);
        Assert.Same(userInterface, Assert.Single(plugin.Capabilities.OfType<UserInterfaceCapability>()).UserInterface);
    }

    [Fact]
    public void BuildFromAssembly_InjectsTheAiServiceCatalog()
    {
        var factory = new DiscoveredPluginFactory();
        var assembly = Assembly.GetExecutingAssembly();
        var first = Assert.Single(factory.BuildFromAssembly(assembly).Capabilities.OfType<AiServiceCapability>());
        var second = Assert.Single(factory.BuildFromAssembly(assembly).Capabilities.OfType<AiServiceCapability>());

        Assert.Same(first.Services, second.Services);
        Assert.Empty(first.Services.AvailableServices);
    }

    [Fact]
    public void BuildFromAssembly_InjectsTemporaryFileServiceAndCleansUpSidecars()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var capability = Assert.Single(plugin.Capabilities.OfType<TemporaryFileCapability>());
        using var first = capability.TemporaryFiles.Create("catalog.db");
        using var second = capability.TemporaryFiles.Create("catalog.db");
        var directory = Path.GetDirectoryName(first.Path)!;
        Assert.NotEqual(first.Path, second.Path);
        Assert.False(File.Exists(first.Path));
        File.WriteAllText(first.Path, "snapshot");
        File.WriteAllText(first.Path + "-wal", "sidecar");

        first.Dispose();

        Assert.False(Directory.Exists(directory));
        Assert.True(Directory.Exists(Path.GetDirectoryName(second.Path)));
        Assert.Throws<ArgumentException>(() => capability.TemporaryFiles.Create("../catalog.db"));
    }

    [Fact]
    public async Task TemporaryFileService_CopiesRemainingContentsAndLeavesSourceOpen()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var capability = Assert.Single(plugin.Capabilities.OfType<TemporaryFileCapability>());
        using var source = new MemoryStream([1, 2, 3]) { Position = 1 };

        using var lease = await capability.TemporaryFiles.CopyFromAsync(source, "catalog.db");

        Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(lease.Path));
        Assert.True(source.CanRead);
    }

    [Fact]
    public async Task TemporaryFileService_DeletesPartialCopyWhenCanceled()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var capability = Assert.Single(plugin.Capabilities.OfType<TemporaryFileCapability>());
        using var source = new InterruptedCopyStream();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            capability.TemporaryFiles.CopyFromAsync(source, "catalog.db"));

        Assert.NotNull(source.DestinationPath);
        Assert.False(Directory.Exists(Path.GetDirectoryName(source.DestinationPath)));
    }

    private sealed class InterruptedCopyStream : MemoryStream
    {
        public string? DestinationPath { get; private set; }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            DestinationPath = Assert.IsType<FileStream>(destination).Name;
            destination.WriteByte(1);
            return Task.FromException(new OperationCanceledException());
        }
    }

    [Fact]
    public void TemporaryFileService_LeasesADirectoryWithItsOwnFilesAndSubdirectories()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var capability = Assert.Single(plugin.Capabilities.OfType<TemporaryFileCapability>());
        using var parent = capability.TemporaryFiles.CreateDirectory();
        using var workspace = capability.TemporaryFiles.CreateDirectory(parent.Path);
        Assert.Equal(parent.Path, Directory.GetParent(workspace.Path)!.FullName);

        var destination = workspace.GetFilePath("catalog.mdb");
        Assert.False(File.Exists(destination));

        var nestedPath = workspace.CreateSubdirectory("extracted");
        using (var file = workspace.CreateFile("extracted/entry.txt"))
        {
            file.WriteByte(42);
        }

        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(Path.Combine(nestedPath, "entry.txt")));
        var extractedFile = new FileInfo(Path.Combine(nestedPath, "entry.txt")) { IsReadOnly = true };
        Assert.Throws<ArgumentException>(() => workspace.GetFilePath(Path.Combine(parent.Path, "outside.txt")));
        Assert.Throws<ArgumentException>(() => workspace.CreateFile("../outside.txt"));
        Assert.False(File.Exists(Path.Combine(parent.Path, "outside.txt")));

        using var unclosed = workspace.CreateFile("unclosed.bin");
        unclosed.WriteByte(3);
        workspace.Dispose();
        Assert.False(unclosed.CanWrite);
        Assert.False(Directory.Exists(workspace.Path));
        extractedFile.Refresh();
        Assert.False(extractedFile.Exists);
        Assert.True(Directory.Exists(parent.Path));
    }

    private sealed class TemporaryFileCapability(ITemporaryFileService temporaryFiles) : IPluginCapability
    {
        public ITemporaryFileService TemporaryFiles { get; } = temporaryFiles;
    }

    [Fact]
    public void BuildFromAssembly_ReturnsDiscoveredPlugin_WhenAssemblyIsCompatible()
    {
        var factory = new DiscoveredPluginFactory();

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Equal("tests.runtime.assembly-plugin", plugin.Id);
        Assert.NotEmpty(plugin.Capabilities);
    }

    [Fact]
    public void BuildFromAssembly_DoesNotValidateHostCompatibility()
    {
        var factory = new DiscoveredPluginFactory();

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Equal(new Version(3, 0, 0), plugin.MinHostVersion);
        Assert.Equal(new Version(3, 0, 0), plugin.MaxHostVersion);
    }

    [Fact]
    public void BuildFromAssembly_ResolvesPrimaryExtensionFromFileFormatCapability()
    {
        var factory = new DiscoveredPluginFactory();

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Equal("test", plugin.PrimaryExtension);
    }

    [Fact]
    public void BuildFromAssembly_UsesAssemblyTitleInsteadOfAssemblyName()
    {
        var factory = new DiscoveredPluginFactory();

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Equal("Runtime Test Plugin", plugin.Name);
        Assert.NotEqual(Assembly.GetExecutingAssembly().GetName().Name, plugin.Name);
        Assert.False(string.IsNullOrWhiteSpace(plugin.Description));
    }

    [Fact]
    public void BuildFromAssembly_SharesAnHttpClientAcrossCapabilityConstructors()
    {
        var discovery = new DiscoveredPluginFactory();
        var assembly = Assembly.GetExecutingAssembly();
        var firstLoad = discovery.BuildFromAssembly(assembly);
        var secondLoad = discovery.BuildFromAssembly(assembly);

        var first = Assert.Single(firstLoad.Capabilities.OfType<HttpClientCapability>());
        var second = Assert.Single(firstLoad.Capabilities.OfType<OtherHttpClientCapability>());
        var reloaded = Assert.Single(secondLoad.Capabilities.OfType<HttpClientCapability>());
        Assert.Same(first.Client, second.Client);
        Assert.Same(first.Client, reloaded.Client);
    }

    [Fact]
    public void BuildFromAssembly_InjectsNetworkAvailabilityWithTheSharedHttpClient()
    {
        var network = new StubNetworkAvailability();
        var factory = new DiscoveredPluginFactory(networkAvailability: network);
        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        var capability = Assert.Single(plugin.Capabilities.OfType<NetworkCapability>());
        Assert.Same(network, capability.Network);
        Assert.Same(Assert.Single(plugin.Capabilities.OfType<HttpClientCapability>()).Client, capability.Client);
    }

    [Fact]
    public void BuildFromAssembly_InjectsTheConfiguredEnvironmentManagerForThePlugin()
    {
        var runtime = SkyCD.Plugin.Runtime.ExternalRuntimes.ExternalRuntimeService.Instance.ForPlugin("test");
        string? requestedPluginId = null;
        var factory = new DiscoveredPluginFactory(resolveRuntimeService: pluginId =>
        {
            requestedPluginId = pluginId;
            return runtime;
        });
        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        var capability = Assert.Single(plugin.Capabilities.OfType<EnvironmentManagerCapability>());
        Assert.Same(runtime, capability.Runtime);
        Assert.Equal(plugin.Id, requestedPluginId);
    }

    private sealed class EnvironmentManagerCapability(
        SkyCD.Runtime.Environments.Management.IRuntimeManager runtime) : IPluginCapability
    {
        public SkyCD.Runtime.Environments.Management.IRuntimeManager Runtime { get; } = runtime;
    }

    [Theory]
    [InlineData(typeof(ConstructorLoggingCapability), true)]
    [InlineData(typeof(EnvironmentManagerCapability), true)]
    [InlineData(typeof(HttpClientCapability), true)]
    [InlineData(typeof(NetworkOnlyCapability), true)]
    [InlineData(typeof(NetworkCapability), true)]
    [InlineData(typeof(IconCapability), true)]
    [InlineData(typeof(TranslationCapability), true)]
    [InlineData(typeof(RegistersTranslationCatalog), true)]
    [InlineData(typeof(CatalogServiceCapability), true)]
    [InlineData(typeof(AiServiceCapability), true)]
    [InlineData(typeof(OptionalCatalogServiceCapability), true)]
    [InlineData(typeof(OptionalOptionsGatherer), true)]
    [InlineData(typeof(UnsupportedCapability), false)]
    [InlineData(typeof(MultipleSupportedConstructors), false)]
    [InlineData(typeof(MultiplePublicConstructors), false)]
    [InlineData(typeof(PrivateOverloadCapability), true)]
    public void MetadataAndActivationAgreeOnConstructorSupport(Type capabilityType, bool supported)
    {
        var assembly = capabilityType.Assembly;
        var platformAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var resolver = new PathAssemblyResolver(platformAssemblies.Append(assembly.Location));
        using var context = new MetadataLoadContext(resolver);
        var metadataAssembly = context.LoadFromAssemblyPath(assembly.Location);
        var metadataCapability = metadataAssembly.GetType(capabilityType.FullName!, throwOnError: true)!;

        Assert.Equal(supported, DiscoveredPluginFactory.SupportsMetadataConstructor(metadataCapability));

        var candidates = PluginEntryScanner.FindEntryAssemblyPaths(AppContext.BaseDirectory, resolver, PluginRuntimeProfile.Options);
        Assert.Contains(assembly.Location, candidates);

        var plugin = new DiscoveredPluginFactory(
            resolveCatalogCollection: _ => new StubCatalogCollection()).BuildFromAssembly(assembly);
        Assert.Equal(supported, plugin.Capabilities.Any(capability => capability.GetType() == capabilityType));
    }

    [Fact]
    public async Task GathererWithOptionalOptionsContributesPropertiesAfterDiscovery()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var gatherer = Assert.Single(plugin.Capabilities.OfType<OptionalOptionsGatherer>());
        var manager = new MediaExtensionManager([new MediaProvider(plugin.Id, plugin.Version.ToString(), gatherer)]);
        using var input = new MetadataGatheringInput { FileName = "source.fake", MimeType = "application/fake" };

        var result = Assert.Single(await manager.ProcessAsync(input,
            _ => Task.FromResult(Stream.Null)));

        Assert.False(result.Failed);
        Assert.Equal("default-title", result.Properties!["title"]);
        Assert.Equal(1L, result.Properties["page-count"]);
    }

    [Fact]
    public void BuildFromAssembly_InjectsExactMimeTypeCollection()
    {
        var collection = new MimeTypeRegistry();
        var factory = new DiscoveredPluginFactory(resolveMimeTypeCollection: () => collection);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Same(collection, Assert.Single(plugin.Capabilities.OfType<MimeTypeCollectionCapability>()).MimeTypes);
        Assert.Empty(new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly())
            .Capabilities.OfType<MimeTypeCollectionCapability>());
    }

    [Fact]
    public void BuildFromAssembly_InjectsApplicationActionLogCollection()
    {
        using var sandbox = new SkyCD.TestSupport.AppDataSandbox();
        using var container = new Container();
        new SkyCD.Core.DependencyInjection.CouchbaseServiceRegistrator().RegisterServices(container);
        var collection = container.Resolve<IActionLogCollection>();
        var factory = new DiscoveredPluginFactory(resolveActionLogCollection: () => collection);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Same(collection, Assert.Single(plugin.Capabilities.OfType<ActionLogCollectionCapability>()).ActionLog);
        Assert.Empty(new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly())
            .Capabilities.OfType<ActionLogCollectionCapability>());
    }

    [Fact]
    public void BuildFromAssembly_InjectsExactCatalogService()
    {
        var service = new StubCatalogCollection();
        var factory = new DiscoveredPluginFactory(resolveCatalogCollection: _ => service);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Same(service, Assert.Single(plugin.Capabilities.OfType<CatalogServiceCapability>()).Catalog);
    }

    [Fact]
    public void BuildFromAssembly_DoesNotProvideFallbackCatalogService()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Empty(plugin.Capabilities.OfType<CatalogServiceCapability>());
    }

    [Fact]
    public void BuildFromAssembly_InjectsOptionalCatalogServiceWhenAvailable()
    {
        var service = new StubCatalogCollection();
        var factory = new DiscoveredPluginFactory(resolveCatalogCollection: _ => service);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Same(service, Assert.Single(plugin.Capabilities.OfType<OptionalCatalogServiceCapability>()).Catalog);
    }

    [Fact]
    public void BuildFromAssembly_ActivatesOptionalCatalogServiceAsNullWhenHostHasNoResolver()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());

        var capability = Assert.Single(plugin.Capabilities.OfType<OptionalCatalogServiceCapability>());
        Assert.Null(capability.Catalog);
    }

    [Fact]
    public void BuildFromAssembly_InjectsCatalogAndFileFormatServicesSeparately()
    {
        var catalog = new StubCatalogCollection();
        var formats = new StubFileFormatService();
        var factory = new DiscoveredPluginFactory(resolveCatalogCollection: _ => catalog,
            resolveFileFormatService: () => formats);
        var assembly = Assembly.GetExecutingAssembly();

        var plugin = factory.BuildFromAssembly(assembly);
        var capability = Assert.Single(plugin.Capabilities.OfType<FileFormatServiceCapability>());
        Assert.Same(catalog, capability.Catalog);
        Assert.Same(formats, capability.FileFormats);

        var withoutFormats = new DiscoveredPluginFactory(resolveCatalogCollection: _ => catalog).BuildFromAssembly(assembly);
        Assert.Empty(withoutFormats.Capabilities.OfType<FileFormatServiceCapability>());
    }

    private sealed class StubFileFormatService : IFileFormatService
    {
        public IReadOnlyList<FileFormatDescriptor> ReadableFormats => [];
        public IReadOnlyList<FileFormatDescriptor> WritableFormats => [];
        public IReadOnlyList<FileFormatDescriptor> ExportOnlyFormats => [];
        public string? DefaultWritingFormatId => null;
        public string? DefaultExportFormatId => null;
        public IFileReaderCapability GetReader(string fileName) => throw new NotSupportedException();
        public IFileWriterCapability GetWriter(string formatId) => throw new NotSupportedException();
    }

    private sealed class FileFormatServiceCapability(ICatalogCollection catalog, IFileFormatService fileFormats)
        : IPluginCapability
    {
        public ICatalogCollection Catalog { get; } = catalog;
        public IFileFormatService FileFormats { get; } = fileFormats;
    }

    private sealed class StubCatalogCollection : ICatalogCollection
    {
        public event EventHandler<ICatalog>? Changed { add { } remove { } }

        private readonly StubCatalog catalog = new();
        private readonly IQueryable<ICatalog> query;

        public StubCatalogCollection()
        {
            query = new[] { (ICatalog)catalog }.AsQueryable();
        }

        public ICatalog Active => catalog;
        public ICatalog? FindById(string id) => id == catalog.Id ? catalog : null;
        public ICatalog CreateTemporary() => throw new NotSupportedException();

        public Type ElementType => query.ElementType;
        public Expression Expression => query.Expression;
        public IQueryProvider Provider => query.Provider;
        public IEnumerator<ICatalog> GetEnumerator() => query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class StubCatalog : ICatalog, ICatalogItemsCollection
    {
        public event EventHandler<CatalogItem>? Changed { add { } remove { } }

        private readonly IQueryable<CatalogItem> query = Array.Empty<CatalogItem>().AsQueryable();

        public SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection Properties => new();
        public string Id => "stub";
        public ICatalogItemsCollection Items => this;
        public void Dispose() { }

        public Type ElementType => query.ElementType;
        public Expression Expression => query.Expression;
        public IQueryProvider Provider => query.Provider;
        public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();


    }

    private sealed class AiServiceCapability(IArtifactIntelligentService services) : IPluginCapability
    {
        public IArtifactIntelligentService Services { get; } = services;
    }

    private sealed class MimeTypeCollectionCapability(IMimeTypeCollection mimeTypes) : IPluginCapability
    {
        public IMimeTypeCollection MimeTypes { get; } = mimeTypes;
    }

    private sealed class ActionLogCollectionCapability(IActionLogCollection actionLog) : IPluginCapability
    {
        public IActionLogCollection ActionLog { get; } = actionLog;
    }

    private sealed class CatalogServiceCapability(ICatalogCollection catalog) : IPluginCapability
    {
        public ICatalogCollection Catalog { get; } = catalog;
    }

    private sealed class OptionalCatalogServiceCapability(ICatalogCollection? catalog = null) : IPluginCapability
    {
        public ICatalogCollection? Catalog { get; } = catalog;
    }

    private sealed class NetworkOnlyCapability(INetworkAvailability network) : IPluginCapability
    {
        public INetworkAvailability Network { get; } = network;
    }

    [Fact]
    public void BuildFromAssembly_CollectsCatalogsOnlyFromActivatedCapabilities()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Contains(plugin.Capabilities, capability => capability is RegistersTranslationCatalog);
        Assert.DoesNotContain(plugin.Capabilities, capability => capability is FailedTranslationRegistration);
        Assert.Same(RegistersTranslationCatalog.Catalog, Assert.Single(plugin.TranslationCatalogs));
    }

    [Fact]
    public void BuildFromAssembly_RegistryRoutesLookupToThePluginScope()
    {
        var plugin = new DiscoveredPluginFactory(
            resolveTranslations: namespaceName => (key => namespaceName + "." + key,
                (key, arguments) => namespaceName + "." + key + "=" + arguments[0]))
            .BuildFromAssembly(Assembly.GetExecutingAssembly());
        var registry = Assert.Single(plugin.Capabilities.OfType<RegistersTranslationCatalog>()).Registry;
        var scope = TranslationNamespace.FromAssemblyName(Assembly.GetExecutingAssembly().GetName().Name, plugin.Id);

        Assert.Equal(scope + ".title", registry.Get("title"));
        Assert.Equal(scope + ".count=2", registry.Format("count", 2));
    }

    private sealed class RegistersTranslationCatalog : IPluginCapability
    {
        public static EmbeddedTranslationCatalog Catalog { get; } =
            new(typeof(RegistersTranslationCatalog).Assembly, "Test.Valid.");

        public ITranslationService Registry { get; }

        public RegistersTranslationCatalog(ITranslationService registry)
        {
            Registry = registry;
            registry.RegisterCatalog(Catalog);
        }
    }

    private sealed class FailedTranslationRegistration : IPluginCapability
    {
        public FailedTranslationRegistration(ITranslationService registry)
        {
            registry.RegisterCatalog(new EmbeddedTranslationCatalog(GetType().Assembly, "Test.Failed."));
            throw new InvalidOperationException("Capability activation failed.");
        }
    }

    private sealed class TranslationCapability(ITranslationService translations) : IPluginCapability
    {
        public ITranslationService Translations { get; } = translations;
    }

    private sealed class UserInterfaceCapability(IUserInterfaceService userInterface) : IPluginCapability
    {
        public IUserInterfaceService UserInterface { get; } = userInterface;
    }

    private sealed class IconCapability(IPluginIconResolver icons) : IPluginCapability
    {
        public IPluginIconResolver Icons { get; } = icons;
    }

    private sealed class UnsupportedCapability(string value) : IPluginCapability
    {
        public string Value { get; } = value;
    }

    private sealed class OptionalOptionsGatherer(ITranslationService registry, string title = "default-title")
        : IMetadataGathererCapability
    {
        public string SourceId => "optional-options";
        public string DisplayName => registry.Get(SourceId);

        public bool IsSupported(MetadataGatheringInput input) => input.MimeType == "application/fake";

        public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            properties["title"] = title;
            properties["page-count"] = 1;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class MultipleSupportedConstructors : IPluginCapability
    {
        public MultipleSupportedConstructors() { }
        public MultipleSupportedConstructors(IHttpClientService client) { }
    }

    private sealed class MultiplePublicConstructors : IPluginCapability
    {
        public MultiplePublicConstructors() { }
        public MultiplePublicConstructors(string value) { }
    }

    private sealed class PrivateOverloadCapability : IPluginCapability
    {
        public PrivateOverloadCapability() : this("") { }
        private PrivateOverloadCapability(string value) { }
    }

    private sealed class StubNetworkAvailability : INetworkAvailability
    {
        public bool IsOnline => true;
        public event EventHandler? ChangedState
        {
            add { }
            remove { }
        }
    }

    private sealed class NetworkCapability(INetworkAvailability network, IHttpClientService client) : IPluginCapability
    {
        public INetworkAvailability Network { get; } = network;
        public IHttpClientService Client { get; } = client;
    }

    private sealed class HttpClientCapability(IHttpClientService client) : IPluginCapability
    {
        public IHttpClientService Client { get; } = client;
    }

    private sealed class OtherHttpClientCapability(IHttpClientService client) : IPluginCapability
    {
        public IHttpClientService Client { get; } = client;
    }
}

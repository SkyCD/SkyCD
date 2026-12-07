using System;
using System.Collections.Generic;
using System.Threading;
using SkyCD.SDK.Capabilities.Sources;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Runtime.Loading;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class DiscoveredPluginFactoryTests
{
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildFromAssembly_UsesDialogConstructorInDesktopAndHeadlessHosts(bool desktop)
    {
        var dialogs = new TestDialogApi();
        var factory = desktop
            ? new DiscoveredPluginFactory(resolveDialogService: () => dialogs)
            : new DiscoveredPluginFactory();

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        var capability = Assert.Single(plugin.Capabilities.OfType<DialogCapability>());
        Assert.NotNull(capability.Dialogs);
        Assert.Same(desktop ? dialogs : DiscoveredPluginFactory.HeadlessDialogService, capability.Dialogs);
        if (!desktop)
        {
            Assert.Equal(QuestionResult.Cancel,
                await capability.Dialogs.ShowAsync("Dialog", 100, 100,
                    _ => throw new InvalidOperationException("Headless discovery must not create dialog content.")));
            Assert.Equal(QuestionResult.Cancel,
                await capability.Dialogs.AskAsync(new QuestionRequest("Confirm", "Continue?", QuestionButtons.YesNo)));
        }
    }

    private sealed class TestDialogApi : IHostDialogService
    {
        public Task<QuestionResult> ShowAsync(string title, int width, int height,
            Func<Action<QuestionResult>, object> createContent) =>
            Task.FromResult(QuestionResult.Cancel);
    }

    public sealed class DialogCapability(IHostDialogService dialogs) : IPluginCapability
    {
        public IHostDialogService Dialogs { get; } = dialogs;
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

    [Theory]
    [InlineData(typeof(ConstructorLoggingCapability), true)]
    [InlineData(typeof(HttpClientCapability), true)]
    [InlineData(typeof(NetworkOnlyCapability), true)]
    [InlineData(typeof(NetworkCapability), true)]
    [InlineData(typeof(DialogCapability), true)]
    [InlineData(typeof(IconCapability), true)]
    [InlineData(typeof(TranslationCapability), true)]
    [InlineData(typeof(SourceRecordCapability), true)]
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

        var candidates = PluginEntryScanner.FindEntryAssemblyPaths(AppContext.BaseDirectory, resolver);
        Assert.Contains(assembly.Location, candidates);

        var plugin = new DiscoveredPluginFactory(
            resolveSourceRecordImporter: () => new StubSourceRecordImporter()).BuildFromAssembly(assembly);
        Assert.Equal(supported, plugin.Capabilities.Any(capability => capability.GetType() == capabilityType));
    }

    [Fact]
    public void BuildFromAssembly_InjectsExactSourceRecordImporter()
    {
        var importer = new StubSourceRecordImporter();
        var factory = new DiscoveredPluginFactory(resolveSourceRecordImporter: () => importer);

        var plugin = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Same(importer, Assert.Single(plugin.Capabilities.OfType<SourceRecordCapability>()).Importer);
    }

    [Fact]
    public void BuildFromAssembly_DoesNotProvideFallbackImportService()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());

        Assert.Empty(plugin.Capabilities.OfType<SourceRecordCapability>());
    }

    private sealed class StubSourceRecordImporter : ISourceRecordImporter
    {
        public string? CatalogPath => null;

        public Task ImportAsync(SourceRecordImport request, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<SourceFolderState>> ReadFoldersAsync(string catalogPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SourceFolderState>>([]);

        public Task SaveFolderAsync(string catalogPath, SourceFolderState folder,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class SourceRecordCapability(ISourceRecordImporter importer) : IPluginCapability
    {
        public ISourceRecordImporter Importer { get; } = importer;
    }

    private sealed class NetworkOnlyCapability(INetworkAvailability network) : IPluginCapability
    {
        public INetworkAvailability Network { get; } = network;
    }

    private sealed class TranslationCapability(ITranslationProvider translations) : IPluginCapability
    {
        public ITranslationProvider Translations { get; } = translations;
    }

    private sealed class IconCapability(IPluginIconResolver icons) : IPluginCapability
    {
        public IPluginIconResolver Icons { get; } = icons;
    }

    private sealed class UnsupportedCapability(string value) : IPluginCapability
    {
        public string Value { get; } = value;
    }

    private sealed class MultipleSupportedConstructors : IPluginCapability
    {
        public MultipleSupportedConstructors() { }
        public MultipleSupportedConstructors(IHttpClient client) { }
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

    private sealed class NetworkCapability(INetworkAvailability network, IHttpClient client) : IPluginCapability
    {
        public INetworkAvailability Network { get; } = network;
        public IHttpClient Client { get; } = client;
    }

    private sealed class HttpClientCapability(IHttpClient client) : IPluginCapability
    {
        public IHttpClient Client { get; } = client;
    }

    private sealed class OtherHttpClientCapability(IHttpClient client) : IPluginCapability
    {
        public IHttpClient Client { get; } = client;
    }
}

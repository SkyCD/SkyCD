using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Services;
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

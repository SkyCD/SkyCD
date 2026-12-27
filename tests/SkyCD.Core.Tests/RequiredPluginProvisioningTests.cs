using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.SDK.Plugins;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class RequiredPluginProvisioningTests
{
    [Fact]
    public void Container_ResolvesServicesFromMultipleDeclaredDependenciesOnly()
    {
        var provider = Plugin("provider", new ProviderCapability("provider"));
        var other = Plugin("other", new OtherProviderCapability());
        var unrelated = Plugin("unrelated", new UnrelatedCapability());
        var container = new DependencyPluginServiceContainer();
        container.BindProviders("consumer", ["provider", "OTHER"], [unrelated, other, provider]);

        Assert.Same(provider.Capabilities.Single(), container.GetService<IProviderCapability>());
        Assert.Same(other.Capabilities.Single(), container.GetService<IOtherCapability>());
        Assert.Same(provider.Capabilities.Single(), container.GetService("marker"));
        Assert.Null(container.GetService<IUnrelatedCapability>());
        Assert.Null(container.GetService("missing"));
    }

    [Fact]
    public void Container_ExcludesMissingAndSelfDependencies()
    {
        var self = Plugin("self", new ProviderCapability("self"));
        var container = new DependencyPluginServiceContainer();
        container.BindProviders("self", ["missing", "self"], [self]);

        Assert.Null(container.GetService<IProviderCapability>());
        Assert.Null(container.GetService("marker"));
    }

    [Fact]
    public void Import_ActivatesAConsumerOnlyWithTheEnabledProvider()
    {
        var consumer = Plugin("consumer", new ConsumerCapability(), requiredPlugins: ["provider"]);
        var provider = Plugin("provider", new ProviderCapability("provider"));

        var enabled = Collection([consumer, provider], Descriptor(consumer), Descriptor(provider));
        Assert.Contains(enabled, plugin => plugin.Id == "consumer");

        var disabled = Collection([consumer, provider], Descriptor(consumer), Descriptor(provider, enabled: false));
        Assert.DoesNotContain(disabled, plugin => plugin.Id == "consumer");
        Assert.DoesNotContain(disabled, plugin => plugin.Id == "provider");
    }

    [Fact]
    public void Import_DoesNotFallBackToAnotherPluginPublishingTheContract()
    {
        var consumer = Plugin("consumer", new ConsumerCapability(), requiredPlugins: ["provider.mapped"]);
        var unrelated = Plugin("provider.unrelated", new ProviderCapability("unrelated"));

        var collection = Collection([consumer, unrelated], Descriptor(consumer), Descriptor(unrelated));

        Assert.DoesNotContain(collection, plugin => plugin.Id == "consumer");
    }

    [Fact]
    public void Import_RefusesASelfProvidingConsumer()
    {
        var consumer = Plugin("self", new ConsumerCapability(), requiredPlugins: ["self"]);

        var collection = Collection([consumer], Descriptor(consumer));

        Assert.Empty(collection);
    }

    [Fact]
    public void Import_RefusesACyclicCapabilityRequirement()
    {
        var first = Plugin("first", new ConsumerCapability(), requiredPlugins: ["second"]);
        var second = Plugin("second", new ConsumerCapability(), requiredPlugins: ["first"]);

        var collection = Collection([first, second], Descriptor(first), Descriptor(second));

        Assert.Empty(collection);
    }

    [Fact]
    public void ToDocument_KeepsAPluginWithAProviderRequirementDisabledByDefault()
    {
        var consumer = Plugin("consumer", new ConsumerCapability(), requiredPlugins: ["provider"]);

        Assert.Equal(["provider"], consumer.RequiredPluginIds);
        Assert.False(consumer.ToDocument().IsEnabled);
    }

    private static DiscoveredPluginCollection Collection(IEnumerable<DiscoveredPlugin> plugins,
        params PluginDocument[] descriptors)
    {
        var collection = new DiscoveredPluginCollection();
        collection.Import(plugins.ToArray(), descriptors);
        return collection;
    }

    private static PluginDocument Descriptor(DiscoveredPlugin plugin, bool enabled = true) => new()
    {
        Id = plugin.Id,
        IsEnabled = enabled,
        IsAvailable = true
    };

    private static DiscoveredPlugin Plugin(string id, IPluginCapability capability,
        Version? version = null, string[]? requiredPlugins = null)
    {
        return new DiscoveredPlugin
        {
            Id = id,
            Name = id,
            Version = version ?? new Version(1, 0),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = id + ".dll",
            Capabilities = [capability],
            NamedServices = new Dictionary<string, object> { ["marker"] = capability },
            RequiredPluginIds = requiredPlugins ?? []
        };
    }

    private interface IProviderCapability : IPluginCapability
    {
    }

    private interface IOtherCapability : IPluginCapability
    {
    }

    // Non-public constructors keep the factory's parameterless-constructor filter from treating these
    // test doubles as capabilities of the runtime test assembly itself.
    private sealed class ProviderCapability : IProviderCapability
    {
        internal ProviderCapability(string marker) => Marker = marker;

        public string Marker { get; }
    }

    private sealed class OtherProviderCapability : IOtherCapability
    {
        internal OtherProviderCapability()
        {
        }
    }

    private interface IUnrelatedCapability : IPluginCapability;

    private sealed class UnrelatedCapability : IUnrelatedCapability
    {
        internal UnrelatedCapability() { }
    }

    private sealed class ConsumerCapability : IPluginCapability
    {
        internal ConsumerCapability() { }
    }
}

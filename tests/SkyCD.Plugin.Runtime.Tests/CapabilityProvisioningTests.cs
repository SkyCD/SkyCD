using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Provisioning;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class CapabilityProvisioningTests
{
    [Fact]
    public void GetProviderIds_ReturnsEachProviderIdOnce()
    {
        var ids = RequiredPluginCapabilities.GetProviderIds(
        [
            new ConsumerCapability("provider.b"),
            new ConsumerCapability("provider.a"),
            new ConsumerCapability("provider.b"),
            new ProviderCapability("plain")
        ]);

        Assert.Equal(["provider.a", "provider.b"], ids);
    }

    [Fact]
    public void ProviderView_ResolvesTheCapabilityTheContractAsksFor()
    {
        var provider = Plugin("provider", new ProviderCapability("provider"));

        var view = RequiredPluginCapabilities.CreateProviderView(provider);

        Assert.Same(provider.Capabilities.Single(), view.GetCapability<IProviderCapability>());
        Assert.Null(view.GetCapability<IOtherCapability>());
    }

    [Fact]
    public void InitializeRequiredProvider_DeliversTheNamedProvidersCapability()
    {
        var consumer = new ConsumerCapability("provider");
        var provider = Plugin("provider", new ProviderCapability("provider"));

        consumer.InitializeRequiredProvider(RequiredPluginCapabilities.CreateProviderView(provider));

        Assert.Same(provider.Capabilities.Single(), consumer.Received);
        Assert.Equal(1, consumer.Initializations);
    }

    [Fact]
    public void InitializeRequiredProvider_AcceptsAnAbsentProvider()
    {
        var consumer = new ConsumerCapability("provider");

        consumer.InitializeRequiredProvider(null);

        Assert.Null(consumer.Received);
        Assert.Equal(1, consumer.Initializations);
    }

    [Fact]
    public void Import_ActivatesAConsumerOnlyWithTheEnabledProvider()
    {
        var consumer = Plugin("consumer", new ConsumerCapability("provider"));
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
        var consumer = Plugin("consumer", new ConsumerCapability("provider.mapped"));
        var unrelated = Plugin("provider.unrelated", new ProviderCapability("unrelated"));

        var collection = Collection([consumer, unrelated], Descriptor(consumer), Descriptor(unrelated));

        Assert.DoesNotContain(collection, plugin => plugin.Id == "consumer");
    }

    [Fact]
    public void Import_RefusesASelfProvidingConsumer()
    {
        var consumer = Plugin("self", new SelfProvidingConsumerCapability());

        var collection = Collection([consumer], Descriptor(consumer));

        Assert.Empty(collection);
    }

    [Fact]
    public void Import_RefusesACyclicCapabilityRequirement()
    {
        var first = Plugin("first", new FirstCapability());
        var second = Plugin("second", new SecondCapability());

        var collection = Collection([first, second], Descriptor(first), Descriptor(second));

        Assert.Empty(collection);
    }

    [Fact]
    public void ToDocument_KeepsAPluginWithAProviderRequirementDisabledByDefault()
    {
        var consumer = Plugin("consumer", new ConsumerCapability("provider"));

        Assert.Equal(["provider"], consumer.RequiredProviderIds);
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
            MinHostVersion = new Version(3, 0),
            FileName = id + ".dll",
            Capabilities = [capability],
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

    private sealed class ConsumerCapability : IPluginCapability, IRequiredPluginCapabilityConsumer
    {
        internal ConsumerCapability(string providerId) => ProviderId = providerId;

        public string ProviderId { get; }

        public IProviderCapability? Received { get; private set; }

        public int Initializations { get; private set; }

        public void InitializeRequiredProvider(IPluginCapabilityProvider? provider)
        {
            Received = provider?.GetCapability<IProviderCapability>();
            Initializations++;
        }
    }

    private sealed class SelfProvidingConsumerCapability : IProviderCapability, IRequiredPluginCapabilityConsumer
    {
        internal SelfProvidingConsumerCapability()
        {
        }

        public string ProviderId => "self";

        public void InitializeRequiredProvider(IPluginCapabilityProvider? provider)
        {
        }
    }

    private sealed class FirstCapability : IPluginCapability, IRequiredPluginCapabilityConsumer
    {
        internal FirstCapability()
        {
        }

        public string ProviderId => "second";

        public void InitializeRequiredProvider(IPluginCapabilityProvider? provider)
        {
        }
    }

    private sealed class SecondCapability : IPluginCapability, IRequiredPluginCapabilityConsumer
    {
        internal SecondCapability()
        {
        }

        public string ProviderId => "first";

        public void InitializeRequiredProvider(IPluginCapabilityProvider? provider)
        {
        }
    }
}

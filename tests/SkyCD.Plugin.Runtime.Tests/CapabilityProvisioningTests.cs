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
    public void SelectProvider_PrefersARequiredPluginOverAHigherVersion()
    {
        var consumer = Plugin("consumer", new ConsumerCapability(), requiredPlugins: ["provider.preferred"]);
        var preferred = Plugin("provider.preferred", new ProviderCapability("preferred"), new Version(1, 0));
        var newer = Plugin("provider.newer", new ProviderCapability("newer"), new Version(9, 0));

        var selected = RequiredPluginCapabilities.SelectProvider(consumer, typeof(IProviderCapability),
            [consumer, preferred, newer]);

        Assert.Same(preferred.Capabilities.Single(), selected);
    }

    [Fact]
    public void SelectProvider_UsesTheHighestVersionThenTheOrdinalPluginId()
    {
        var consumer = Plugin("consumer", new ConsumerCapability());
        var older = Plugin("provider.older", new ProviderCapability("older"), new Version(1, 0));
        var newerB = Plugin("provider.b", new ProviderCapability("b"), new Version(2, 0));
        var newerA = Plugin("provider.a", new ProviderCapability("a"), new Version(2, 0));

        var selected = RequiredPluginCapabilities.SelectProvider(consumer, typeof(IProviderCapability),
            [consumer, newerB, older, newerA]);

        Assert.Same(newerA.Capabilities.Single(), selected);
    }

    [Fact]
    public void SelectProvider_ReturnsNullWithoutAnotherProvider()
    {
        var consumer = Plugin("consumer", new SelfProvidingConsumerCapability());

        Assert.Null(RequiredPluginCapabilities.SelectProvider(consumer, typeof(IProviderCapability), [consumer]));
    }

    [Fact]
    public void Initialize_DeliversTheProviderAndAcceptsNull()
    {
        var consumer = new ConsumerCapability();
        var provider = new ProviderCapability("provider");

        RequiredPluginCapabilities.Initialize(consumer, typeof(IProviderCapability), provider);
        Assert.Same(provider, consumer.Received);

        RequiredPluginCapabilities.Initialize(consumer, typeof(IProviderCapability), null);
        Assert.Null(consumer.Received);
        Assert.Equal(2, consumer.Initializations);
    }

    [Fact]
    public void Initialize_RejectsACapabilityThatDoesNotConsumeTheContract()
    {
        var provider = new ProviderCapability("provider");

        Assert.Throws<ArgumentException>(() =>
            RequiredPluginCapabilities.Initialize(provider, typeof(IProviderCapability), provider));
    }

    [Fact]
    public void GetRequirementTypes_ReturnsEachContractOnce()
    {
        var types = RequiredPluginCapabilities.GetRequirementTypes(
            [new ConsumerCapability(), new BothConsumerCapability(), new ProviderCapability("plain")]);

        Assert.Equal([typeof(IProviderCapability)], types);
    }

    [Fact]
    public void Import_ActivatesAConsumerOnlyWithTheEnabledProvider()
    {
        var consumer = Plugin("consumer", new ConsumerCapability());
        var provider = Plugin("provider", new ProviderCapability("provider"));

        var enabled = Collection([consumer, provider], Descriptor(consumer), Descriptor(provider));
        Assert.Contains(enabled, plugin => plugin.Id == "consumer");

        var disabled = Collection([consumer, provider], Descriptor(consumer), Descriptor(provider, enabled: false));
        Assert.DoesNotContain(disabled, plugin => plugin.Id == "consumer");
        Assert.DoesNotContain(disabled, plugin => plugin.Id == "provider");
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
    public void Import_PicksOneProviderWhenTwoPublishTheContract()
    {
        var consumer = Plugin("consumer", new ConsumerCapability());
        var first = Plugin("provider.first", new ProviderCapability("first"), new Version(1, 0));
        var second = Plugin("provider.second", new ProviderCapability("second"), new Version(2, 0));

        var collection = Collection([consumer, first, second],
            Descriptor(consumer), Descriptor(first), Descriptor(second));

        Assert.Contains(collection, plugin => plugin.Id == "consumer");
        var selected = RequiredPluginCapabilities.SelectProvider(
            collection.Single(plugin => plugin.Id == "consumer"),
            typeof(IProviderCapability),
            collection);
        Assert.Same(second.Capabilities.Single(), selected);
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

    private sealed class ConsumerCapability : IPluginCapability,
        IRequiredPluginCapabilityConsumer<IProviderCapability>
    {
        internal ConsumerCapability()
        {
        }

        public IProviderCapability? Received { get; private set; }

        public int Initializations { get; private set; }

        public void InitializeRequiredCapability(IProviderCapability? capability)
        {
            Received = capability;
            Initializations++;
        }
    }

    private sealed class BothConsumerCapability : IPluginCapability,
        IRequiredPluginCapabilityConsumer<IProviderCapability>
    {
        internal BothConsumerCapability()
        {
        }

        public void InitializeRequiredCapability(IProviderCapability? capability)
        {
        }
    }

    private sealed class SelfProvidingConsumerCapability : IProviderCapability,
        IRequiredPluginCapabilityConsumer<IProviderCapability>
    {
        internal SelfProvidingConsumerCapability()
        {
        }

        public void InitializeRequiredCapability(IProviderCapability? capability)
        {
        }
    }

    private sealed class FirstCapability : IProviderCapability, IRequiredPluginCapabilityConsumer<IOtherCapability>
    {
        internal FirstCapability()
        {
        }

        public void InitializeRequiredCapability(IOtherCapability? capability)
        {
        }
    }

    private sealed class SecondCapability : IOtherCapability, IRequiredPluginCapabilityConsumer<IProviderCapability>
    {
        internal SecondCapability()
        {
        }

        public void InitializeRequiredCapability(IProviderCapability? capability)
        {
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CommandDotNet;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Couchbase;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationIntegrationTests
{
    [Fact]
    public async Task HostRoutesTranslationWithoutAPluginDependency()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("state"));

        var fixtureAssembly = Assembly.Load("SkyCD.Plugin.Sample.HostFixture");
        var factory = new DiscoveredPluginFactory(getPluginSettings: _ => new Dictionary<string, string?>());
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), factory,
            new RepositoryManager(database).For<PluginDocument>());
        var provider = factory.BuildFromAssembly(fixtureAssembly);
        var generator = factory.BuildFromAssembly(typeof(GenDescPlugin).Assembly);
        var consumer = factory.BuildFromAssembly(typeof(TranslationConsumer).Assembly);

        Assert.Single(provider.Capabilities.OfType<IAutomaticTranslatorCapability>());
        Assert.Empty(generator.RequiredProviderIds);
        manager.ApplyDiscovery(new PluginDiscovery([provider, generator, consumer], []));
        manager.SavePluginEnabledStates([(provider.Id, true), (generator.Id, true)]);
        manager.ApplyDiscovery(new PluginDiscovery([provider, generator, consumer], []));

        var group = Assert.Single(manager.Plugins.Single(plugin => plugin.Id == generator.Id)
            .Capabilities.OfType<ICliPluginCapability>(), command => command.GetType().Name == "GenDescCliCommand");
        Assert.NotNull(group.GetType().GetProperty("Description")!.GetCustomAttribute<SubcommandAttribute>());

        var service = Assert.Single(consumer.Capabilities.OfType<TranslationConsumer>()).Service;
        var configured = Assert.Single(service.ConfiguredAutomaticTranslators);
        Assert.Equal("Story (lt)", await service.DoAutomaticTranslatationAsync(configured.Id, "Story", "lt"));
    }

    private sealed class TranslationConsumer(ITranslationService service) : IPluginCapability
    {
        public ITranslationService Service { get; } = service;
    }
}

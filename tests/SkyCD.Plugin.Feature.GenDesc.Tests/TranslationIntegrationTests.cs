using System.Runtime.Loader;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Couchbase;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.TestSupport;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.SDK.Capabilities.Provisioning;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationIntegrationTests
{
    [Fact]
    public async Task HostSuppliesTranslationToAnIndependentPluginThroughTheContractHook()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("state"));
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            new RepositoryManager(database).For<PluginDocument>());
        var provider = new FixtureTranslator();
        var consumer = new TranslationConsumer();
        var hookOnly = new TranslationConsumer();
        var discovery = new PluginDiscovery(
        [
            Plugin(GenDescPlugin.TranslationProviderId, provider),
            Plugin("test.translation-consumer", consumer, [GenDescPlugin.TranslationProviderId]),
            Plugin("test.hook-only-consumer", hookOnly)
        ], []);

        manager.ApplyDiscovery(discovery);
        DisposeAll(PluginServiceRegistrator.InitializeRequiredPluginConsumers(manager.Plugins.ToList()));
        Assert.Null(consumer.Translator);
        // The hook's provider id counts as a plugin requirement, so both consumers start disabled.
        Assert.Null(hookOnly.Translator);
        manager.SavePluginEnabledStates([("test.translation-consumer", true), ("test.hook-only-consumer", true)]);
        manager.ApplyDiscovery(discovery);
        var containers = PluginServiceRegistrator.InitializeRequiredPluginConsumers(manager.Plugins.ToList());

        var translator = Assert.IsAssignableFrom<ITranslator>(consumer.Translator);
        Assert.Same(translator, hookOnly.Translator);
        Assert.Equal("Istorija", Assert.Single(await translator.TranslateAsync(["Story"], "lt", CancellationToken.None)));
        DisposeAll(containers);

        static void DisposeAll(IReadOnlyList<IContainer> providerContainers)
        {
            foreach (var container in providerContainers)
            {
                container.Dispose();
            }
        }

        static DiscoveredPlugin Plugin(string id, IPluginCapability capability, string[]? dependencies = null) => new()
        {
            Id = id,
            Name = id,
            Version = new Version(1, 0),
            MinHostVersion = new Version(3, 0),
            FileName = id + ".dll",
            Capabilities = [capability],
            RequiredPluginIds = dependencies ?? []
        };
    }

    [Fact]
    public void PackagedGenDescOnlyActivatesWithItsEnabledProvider()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("state"));
        var pluginRoot = workspace.CreateDirectory("plugins");
        CopyPlugin(typeof(GenDescPlugin), "GenDesc");
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            new RepositoryManager(database).For<PluginDocument>());

        manager.Discover(pluginRoot, new Version(3, 0, 0));
        Assert.Contains(manager.AvailablePlugins, plugin => plugin.Id == "skycd.ai-gendesc");
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");

        manager.SavePluginEnabledStates([("skycd.ai-gendesc", true)]);
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");

        var packagedGenerator = Assert.Single(manager.AvailablePlugins, plugin => plugin.Id == "skycd.ai-gendesc");
        var discovery = new PluginDiscovery(
        [
            packagedGenerator,
            new DiscoveredPlugin
            {
                Id = GenDescPlugin.TranslationProviderId,
                Name = "Fixture translator",
                Version = new Version(1, 0),
                MinHostVersion = new Version(3, 0),
                FileName = "fixture.translation.dll",
                Capabilities = [new FixtureTranslator()]
            }
        ], []);
        manager.ApplyDiscovery(discovery);
        manager.SavePluginEnabledStates([(GenDescPlugin.TranslationProviderId, false)]);
        manager.ApplyDiscovery(discovery);
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");

        manager.SavePluginEnabledStates([(GenDescPlugin.TranslationProviderId, true)]);
        manager.ApplyDiscovery(discovery);
        var provider = Assert.Single(manager.Plugins, plugin => plugin.Id == GenDescPlugin.TranslationProviderId);
        Assert.Single(provider.Capabilities.OfType<ITranslator>());
        var generator = Assert.Single(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");
        Assert.NotEmpty(generator.Capabilities.OfType<ICliPluginCapability>());
        var group = Assert.Single(generator.Capabilities.OfType<ICliPluginCapability>(),
            command => command.GetType().Name == "GenDescCliCommand");
        Assert.NotNull(group.GetType().GetProperty("Description")!.GetCustomAttribute<SubcommandAttribute>());

        void CopyPlugin(Type type, string folder)
        {
            var path = type.Assembly.Location;
            var target = Directory.CreateDirectory(Path.Combine(pluginRoot, folder));
            File.Copy(path, Path.Combine(target.FullName, Path.GetFileName(path)));
        }
    }

    [Theory]
    [InlineData(false)]
#if MARKETPLACE_CONFORMANCE
    [InlineData(true)]
#endif
    public void InstalledProviderAndGenDescShareTheContractAcrossPluginFolders(bool marketplace)
    {
        using var workspace = new TestWorkspace();
        var providerName = marketplace ? "SkyCD.Plugin.Feature.Translation" : "SkyCD.Plugin.Sample.HostFixture";
        var providerFile = providerName + ".dll";
        var genDescAssembly = typeof(GenDescPlugin).Assembly;
        var genDescFolder = workspace.CreateDirectory("GenDesc");
        var translationFolder = workspace.CreateDirectory("Translation");
        File.Copy(genDescAssembly.Location, Path.Combine(genDescFolder, Path.GetFileName(genDescAssembly.Location)));
        File.Copy(Path.Combine(AppContext.BaseDirectory, providerFile), Path.Combine(translationFolder, providerFile));

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        var assemblies = factory.BuildFromPaths([genDescFolder, translationFolder]);
        var provider = Assert.Single(assemblies, assembly => assembly.GetName().Name == providerName);
        var consumer = Assert.Single(assemblies, assembly => assembly.GetName().Name == genDescAssembly.GetName().Name);

        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(provider));
        Assert.DoesNotContain(consumer.GetReferencedAssemblies(), reference => reference.Name == providerName);

        var discover = new DiscoveredPluginFactory();
        var translation = discover.BuildFromAssembly(provider);
        var genDesc = discover.BuildFromAssembly(consumer);
        var genDescCapability = Assert.Single(genDesc.Capabilities,
            capability => capability.GetType().FullName == typeof(GenDescPlugin).FullName);
        var translator = Assert.Single(translation.Capabilities.OfType<ITranslator>());
        var containers = PluginServiceRegistrator.InitializeRequiredPluginConsumers([translation, genDesc]);

        try
        {
            var field = genDescCapability.GetType().GetField("translator", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.Same(translator, field?.GetValue(genDescCapability));
        }
        finally
        {
            foreach (var container in containers)
            {
                container.Dispose();
            }
        }
    }

    private sealed class TranslationConsumer : IRequiredPluginConsumer, IPluginCapability
    {
        public ITranslator? Translator { get; private set; }

        public string ProviderId => GenDescPlugin.TranslationProviderId;

        public void InitializeRequiredPlugin(IPluginServiceContainer? provider) =>
            Translator = provider?.GetService<ITranslator>();
    }

    private sealed class FixtureTranslator : ITranslator
    {
        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
            CancellationToken cancellationToken)
        {
            Assert.Equal(["Story"], values);
            Assert.Equal("lt", language);
            return Task.FromResult<IReadOnlyList<string>>(["Istorija"]);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Couchbase;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Feature.Translation;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.TestSupport;
using SkyCD.Plugin.Feature.Translation.Contracts;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Feature.Translation")]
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
        using var client = new HttpClient(new TranslationHandler());
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?> { ["google.apiKey"] = "test-key" });
        var consumer = new TranslationConsumer();
        var hookOnly = new TranslationConsumer();
        var discovery = new PluginDiscovery(
        [
            Plugin(ITranslator.ProviderId, provider),
            Plugin("test.translation-consumer", consumer, [ITranslator.ProviderId]),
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

        CopyPlugin(typeof(TranslationPlugin), "Translation");
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        manager.SavePluginEnabledStates([(ITranslator.ProviderId, false)]);
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");

        manager.SavePluginEnabledStates([(ITranslator.ProviderId, true)]);
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        var provider = Assert.Single(manager.Plugins, plugin => plugin.Id == ITranslator.ProviderId);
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
            var contract = typeof(ITranslator).Assembly.Location;
            File.Copy(contract, Path.Combine(target.FullName, Path.GetFileName(contract)));
        }
    }

    private sealed class TranslationConsumer : ITranslationConsumer, IPluginCapability
    {
        public ITranslator? Translator { get; private set; }

        public void InitializeTranslation(ITranslator translator) => Translator = translator;
    }

    private sealed class TranslationHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://translation.googleapis.com/language/translate/v2", request.RequestUri!.AbsoluteUri);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = body.RootElement;
            Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
            Assert.Equal("lt", root.GetProperty("target").GetString());
            Assert.Equal("Story", root.GetProperty("q")[0].GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":{"translations":[{"translatedText":"Istorija"}]}}""")
            };
        }
    }
}

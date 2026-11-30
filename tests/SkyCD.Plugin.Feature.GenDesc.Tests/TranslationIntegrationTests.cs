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
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Couchbase;
using SkyCD.GenDesc.Translation;
using SkyCD.Plugin.Feature.Translation;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationIntegrationTests
{
    [Fact]
    public async Task SelectedAiBackendReceivesOnlyTheSuppliedTranslationValues()
    {
        using var client = new HttpClient();
        var provider = new TranslationPlugin(client, _ => throw new InvalidOperationException("Unexpected cloud request."));
        var aiText = new RecordingAiText();
        provider.InitializeAiTextGeneration(aiText);
        provider.ApplySettings(new Dictionary<string, string?> { ["backend"] = "ai:provider/model" });

        var result = await provider.TranslateAsync(["Story"], "lt", CancellationToken.None);

        Assert.Equal("Istorija", Assert.Single(result));
        var request = Assert.Single(aiText.Requests);
        Assert.Equal("provider/model", request.TargetId);
        Assert.Equal("Story", request.Input);
        Assert.Contains("Lithuanian", request.Instructions);
    }

    private sealed class RecordingAiText : IAiTextGenerationApi
    {
        public List<AiTextRequest> Requests { get; } = [];

        public IReadOnlyList<AiTextTarget> GetTargets() => [];

        public Task<string> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult("Istorija");
        }
    }

    [Theory]
    [InlineData("google", "https://translation.googleapis.com/language/translate/v2")]
    [InlineData("deepl-free", "https://api-free.deepl.com/v2/translate")]
    [InlineData("deepl-pro", "https://api.deepl.com/v2/translate")]
    [InlineData("azure", "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to=lt")]
    public async Task ProviderSendsPlainTextAsAnAuthenticatedPost(string backend, string endpoint)
    {
        using var client = new HttpClient(new TranslationHandler(backend, endpoint));
        var provider = new TranslationPlugin(client, _ => "test-key");
        provider.ApplySettings(new System.Collections.Generic.Dictionary<string, string?> { ["backend"] = backend });

        var result = await provider.TranslateAsync(["Story"], "lt", CancellationToken.None);

        Assert.Equal("Istorija", Assert.Single(result));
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
        manager.SavePluginEnabledStates([(IGenDescTranslator.ProviderId, false)]);
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == "skycd.ai-gendesc");

        manager.SavePluginEnabledStates([(IGenDescTranslator.ProviderId, true)]);
        manager.Discover(pluginRoot, new Version(3, 0, 0));
        var provider = Assert.Single(manager.Plugins, plugin => plugin.Id == IGenDescTranslator.ProviderId);
        Assert.Single(provider.Capabilities.OfType<IGenDescTranslator>());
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
            var contract = typeof(IGenDescTranslator).Assembly.Location;
            File.Copy(contract, Path.Combine(target.FullName, Path.GetFileName(contract)));
        }
    }

    private sealed class TranslationHandler(string backend, string endpoint) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(endpoint, request.RequestUri!.AbsoluteUri);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = body.RootElement;
            string response;
            switch (backend)
            {
                case "azure":
                    Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("Ocp-Apim-Subscription-Key")));
                    Assert.Equal("Story", root[0].GetProperty("Text").GetString());
                    response = """[{"translations":[{"text":"Istorija","to":"lt"}]}]""";
                    break;
                case "deepl-free":
                case "deepl-pro":
                    Assert.Equal("DeepL-Auth-Key test-key", Assert.Single(request.Headers.GetValues("Authorization")));
                    Assert.Equal("LT", root.GetProperty("target_lang").GetString());
                    Assert.Equal("Story", root.GetProperty("text")[0].GetString());
                    response = """{"translations":[{"text":"Istorija"}]}""";
                    break;
                default:
                    Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
                    Assert.Equal("lt", root.GetProperty("target").GetString());
                    Assert.Equal("text", root.GetProperty("format").GetString());
                    Assert.Equal("Story", root.GetProperty("q")[0].GetString());
                    response = """{"data":{"translations":[{"translatedText":"Istorija"}]}}""";
                    break;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response)
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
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
using SkyCD.Translation.Contracts;
using SkyCD.Plugin.Feature.Translation;
using SkyCD.Plugin.Feature.Translation.Configuration;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationIntegrationTests
{
    [Fact]
    public void TranslationsPage_ProvidesSettingsTextForBothApplicationLanguages()
    {
        var service = new LocalizationService();
        service.Register("plugins." + ITranslator.ProviderId, new TranslationsPage());

        var english = CultureInfo.GetCultureInfo("en");
        var lithuanian = CultureInfo.GetCultureInfo("lt-LT");
        Assert.Equal("Translations", service.Get(TranslationSettingsText.Title, english));
        Assert.Equal("Vertimai", service.Get(TranslationSettingsText.Title, lithuanian));
        Assert.Equal("Teikėjas", service.Get(TranslationSettingsText.Provider, lithuanian));
        Assert.Equal("API raktas", service.Get(TranslationSettingsText.ApiKey, lithuanian));
        Assert.Equal("Regionas", service.Get(TranslationSettingsText.Region, lithuanian));
        foreach (var backend in TranslationBackend.All)
        {
            var key = Assert.IsType<string>(backend.SetupKey);
            Assert.NotEqual(key, service.Get(key, english));
            Assert.NotEqual(service.Get(key, english), service.Get(key, lithuanian));
            var linkKey = Assert.IsType<string>(backend.SetupLinkKey);
            Assert.NotEqual(linkKey, service.Get(linkKey, english));
            Assert.NotEqual(service.Get(linkKey, english), service.Get(linkKey, lithuanian));
        }
    }

    [Theory]
    [InlineData("google", "https://console.cloud.google.com/apis/credentials")]
    [InlineData("deepl-free", "https://www.deepl.com/en/your-account/keys")]
    [InlineData("deepl-pro", "https://www.deepl.com/en/your-account/keys")]
    [InlineData("azure", "https://portal.azure.com/#create/Microsoft.CognitiveServicesTextTranslation")]
    public void SetupLinksPointAtOfficialCredentialPages(string backendId, string expectedUrl)
    {
        var backend = Assert.Single(TranslationBackend.All, candidate => candidate.Id == backendId);

        Assert.Equal(expectedUrl, backend.SetupUrl);
        Assert.True(Uri.TryCreate(backend.SetupUrl, UriKind.Absolute, out var uri));
        Assert.Equal(Uri.UriSchemeHttps, uri!.Scheme);
    }

    [Theory]
    [InlineData("google", "billing")]
    [InlineData("deepl-free", "Free plan")]
    [InlineData("deepl-pro", "paid plan")]
    [InlineData("azure", "region")]
    public void SetupTextExplainsProviderRequirements(string backendId, string expectedText)
    {
        var service = new LocalizationService();
        service.Register("plugins." + ITranslator.ProviderId, new TranslationsPage());
        var backend = Assert.Single(TranslationBackend.All, candidate => candidate.Id == backendId);

        Assert.Contains(expectedText, service.Get(Assert.IsType<string>(backend.SetupKey),
            CultureInfo.GetCultureInfo("en")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KeylessAiBackendHasNoSetupLinkOrKey()
    {
        var backend = TranslationBackend.FromSettings(new Dictionary<string, string?>
        {
            ["backend"] = "ai:provider/model"
        });

        Assert.Null(backend.ApiKeySetting);
        Assert.Null(backend.SetupUrl);
        Assert.Null(backend.SetupLinkKey);
    }

    [Fact]
    public async Task SelectedAiBackendReceivesOnlyTheSuppliedTranslationValues()
    {
        using var client = new HttpClient();
        var provider = new TranslationPlugin(client);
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

    [Fact]
    public async Task HostSuppliesTranslationToAnIndependentPluginThatDeclaresTheDependency()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("state"));
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            new RepositoryManager(database).For<PluginDocument>());
        using var client = new HttpClient(new TranslationHandler("google",
            "https://translation.googleapis.com/language/translate/v2"));
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?> { ["google.apiKey"] = "test-key" });
        var consumer = new TranslationConsumer();
        var unrelated = new TranslationConsumer();
        var discovery = new PluginDiscovery(
        [
            Plugin(ITranslator.ProviderId, provider),
            Plugin("test.translation-consumer", consumer, [ITranslator.ProviderId]),
            Plugin("test.undeclared-consumer", unrelated)
        ], []);

        manager.ApplyDiscovery(discovery);
        Assert.Null(consumer.Translator);
        manager.SavePluginEnabledStates([("test.translation-consumer", true)]);
        manager.ApplyDiscovery(discovery);

        Assert.Null(unrelated.Translator);
        var translator = Assert.IsAssignableFrom<ITranslator>(consumer.Translator);
        Assert.Equal("Istorija", Assert.Single(await translator.TranslateAsync(["Story"], "lt", CancellationToken.None)));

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

    private sealed class TranslationConsumer : ITranslationConsumer, IPluginCapability
    {
        public ITranslator? Translator { get; private set; }

        public void InitializeTranslation(ITranslator translator) => Translator = translator;
    }

    [Theory]
    [InlineData("google", "https://translation.googleapis.com/language/translate/v2")]
    [InlineData("deepl-free", "https://api-free.deepl.com/v2/translate")]
    [InlineData("deepl-pro", "https://api.deepl.com/v2/translate")]
    [InlineData("azure", "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to=lt")]
    public async Task ProviderSendsPlainTextAsAnAuthenticatedPost(string backend, string endpoint)
    {
        using var client = new HttpClient(new TranslationHandler(backend, endpoint));
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = backend,
            [$"{backend}.apiKey"] = "test-key",
            ["azure.region"] = "westeurope"
        });

        var result = await provider.TranslateAsync(["Story"], "lt", CancellationToken.None);

        Assert.Equal("Istorija", Assert.Single(result));
    }

    [Theory]
    [InlineData("google", "{\"data\":{\"translations\":[{\"translatedText\":\"\"}]}}")]
    [InlineData("google", "{\"data\":{\"translations\":[{\"translatedText\":\"   \"}]}}")]
    [InlineData("azure", "[{\"translations\":[{\"text\":\"\"}]}]")]
    [InlineData("azure", "[{\"translations\":[{\"text\":\"   \"}]}]")]
    [InlineData("deepl-free", "{\"translations\":[{\"text\":\"\"}]}")]
    [InlineData("deepl-free", "{\"translations\":[{\"text\":\"   \"}]}")]
    [InlineData("deepl-pro", "{\"translations\":[{\"text\":\"\"}]}")]
    [InlineData("deepl-pro", "{\"translations\":[{\"text\":\"   \"}]}")]
    public async Task ProviderRejectsBlankTranslationResults(string backend, string response)
    {
        using var client = new HttpClient(new FixedResponseHandler(response));
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = backend,
            [$"{backend}.apiKey"] = "test-key"
        });

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => provider.TranslateAsync(["Hello world"], "de", CancellationToken.None));

        Assert.Contains("service returned an empty result", exception.Message);
    }

    [Fact]
    public async Task MicrosoftProviderRejectsMissingTranslationEntry()
    {
        using var client = new HttpClient(new FixedResponseHandler("[{\"translations\":[]}]"));
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = "azure",
            ["azure.apiKey"] = "test-key"
        });

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => provider.TranslateAsync(["Hello world"], "de", CancellationToken.None));

        Assert.Contains("service returned an empty result", exception.Message);
    }

    [Theory]
    [InlineData("azure", 26000, 'a', 2, 2)]
    [InlineData("google", 48000, 'a', 3, 2)]
    [InlineData("google", 12000, 'é', 3, 3)]
    public async Task ProviderBatchesWithinRequestLimitsInOrder(
        string backend, int length, char character, int count, int expectedRequests)
    {
        using var handler = new RequestLimitHandler(backend);
        using var client = new HttpClient(handler);
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = backend,
            [$"{backend}.apiKey"] = "test-key"
        });
        var values = Enumerable.Range(0, count).Select(index => index + new string(character, length)).ToArray();

        var translated = await provider.TranslateAsync(values, "lt", CancellationToken.None);

        Assert.Equal(Enumerable.Range(0, count).Select(index => index.ToString(CultureInfo.InvariantCulture)), translated);
        Assert.Equal(expectedRequests, handler.RequestCount);
    }

    [Theory]
    [InlineData("azure", 50_001)]
    [InlineData("google", 100_000)]
    public async Task IndividuallyOversizedValueFailsBeforeSending(string backend, int length)
    {
        using var handler = new RequestLimitHandler(backend);
        using var client = new HttpClient(handler);
        var provider = new TranslationPlugin(client);
        provider.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = backend,
            [$"{backend}.apiKey"] = "test-key"
        });

        var failure = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            provider.TranslateAsync([new string('a', length)], "lt", CancellationToken.None));

        Assert.Contains("request limit", failure.Message);
        Assert.Equal(0, handler.RequestCount);
    }

    private sealed class RequestLimitHandler(string backend) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            using var json = JsonDocument.Parse(bytes);
            var azure = backend == "azure";
            var values = azure
                ? json.RootElement.EnumerateArray().Select(item => item.GetProperty("Text").GetString()!).ToArray()
                : json.RootElement.GetProperty("q").EnumerateArray().Select(item => item.GetString()!).ToArray();
            if (azure ? values.Sum(value => value.Length) > 50_000 : bytes.Length > 100_000)
                return new HttpResponseMessage(HttpStatusCode.BadRequest);

            var response = azure
                ? JsonSerializer.Serialize(values.Select(value => new { translations = new[] { new { text = value[..1] } } }))
                : JsonSerializer.Serialize(new { data = new { translations = values.Select(value => new { translatedText = value[..1] }) } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }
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
                    Assert.Equal("westeurope", Assert.Single(request.Headers.GetValues("Ocp-Apim-Subscription-Region")));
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

    private sealed class FixedResponseHandler(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response)
            });
    }
}

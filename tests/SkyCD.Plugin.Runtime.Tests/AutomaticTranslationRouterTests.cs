using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Capabilities.Configuration;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class AutomaticTranslationRouterTests
{
    [Fact]
    public async Task RoutesConfiguredMethodsAndThinkingModelsBySeparateIds()
    {
        var provider = new TranslationProvider();
        var thinking = new AiProvider(true);
        var ordinary = new AiProvider(false);
        DiscoveredPlugin[] active =
        [
            new()
            {
                Id = "provider",
                Name = "Provider",
                FileName = "provider.dll",
                Version = new Version(1, 0),
                MinHostVersion = new Version(3, 0),
                Capabilities = [provider, thinking, ordinary]
            }
        ];
        IReadOnlyDictionary<string, string?> settings = new Dictionary<string, string?> { ["paid"] = "configured" };
        var ai = new PluginAIServices(() => active, NullLogger.Instance);
        var router = new AutomaticTranslationRouter(() => active, _ => settings, ai, NullLogger.Instance);

        Assert.Collection(router.Configured,
            free => Assert.Equal("provider/free", free.Id),
            paid => Assert.Equal("provider/paid", paid.Id),
            model => Assert.Equal("ai:provider/thinking", model.Id));

        Assert.Equal("paid:hello:en:de", await router.TranslateAsync("provider/paid", "hello", "en", "de", default));
        Assert.Same(settings, provider.ReceivedSettings);
        Assert.Equal("AI translation", await router.TranslateAsync("ai:provider/thinking", "hello", null, "de", default));
        Assert.Contains("German", thinking.Instructions);
        Assert.Null(ordinary.Instructions);

        settings = new Dictionary<string, string?>();
        Assert.DoesNotContain(router.Configured, service => service.Id == "provider/paid");
        await Assert.ThrowsAsync<AutomaticTranslatorUnavailableException>(
            () => router.TranslateAsync("provider/paid", "hello", null, "de", default));
        active = [];
        Assert.Empty(router.Configured);
    }

    private sealed class TranslationProvider : IAutomaticTranslatorCapability
    {
        public string Name => "Provider";
        public byte[] Icon => [];
        public IReadOnlyList<AutomaticTranslationMethod> Methods => [new("free", "Free"), new("paid", "Paid")];

        public IReadOnlyDictionary<string, string?>? ReceivedSettings { get; private set; }

        public IReadOnlyList<string> GetConfiguredMethodIds(IReadOnlyDictionary<string, string?> settings) =>
            settings.ContainsKey("paid") ? ["free", "paid"] : ["free"];

        public Task<PluginConfigurationPage?> GetFormFieldsAsync(string methodId,
            IReadOnlyDictionary<string, string?> settings, CancellationToken cancellationToken = default) =>
            Task.FromResult<PluginConfigurationPage?>(null);

        public Task<string> TranslateAsync(string methodId, IReadOnlyDictionary<string, string?> settings,
            string text, string? langFrom, string langTo, CancellationToken cancellationToken = default)
        {
            ReceivedSettings = settings;
            return Task.FromResult($"{methodId}:{text}:{langFrom}:{langTo}");
        }
    }

    private sealed class AiProvider(bool isThinking) : IArtifactIntelligentServicesProvider, IArtificialIntelligenceService
    {
        public IReadOnlyList<IArtificialIntelligenceService> AvailableAIServiceProviders => [this];
        public string Id => isThinking ? "thinking" : "ordinary";
        public string Name => Id;
        public string Model => Id;
        public AIReasoningLevel Reasoning => AIReasoningLevel.None;
        public bool? IsThinking => isThinking;
        public long ContextWindow => 0;
        public byte[] Icon => [];
        public string ProcessingLocation => "local";
        public IReadOnlyList<string> AttachmentMediaTypes => [];
        public string? Instructions { get; private set; }

        public Task<AIResponse> AskAsync(string text, string? instructions = null, AttachedFile[]? files = null,
            CancellationToken cancellationToken = default)
        {
            Instructions = instructions;
            return Task.FromResult(new AIResponse("AI translation"));
        }
    }
}

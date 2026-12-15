using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.SDK.Capabilities.AutoTranslation;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class AutomaticTranslationRouterTests
{
    [Fact]
    public async Task RoutesConfiguredMethodsAndThinkingModelsBySeparateIds()
    {
        var provider = new TranslationProvider { PaidConfigured = true };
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
        var ai = new PluginAIServices(() => active, NullLogger.Instance);
        var router = new PluginAutomaticTranslationServices(() => active, ai, NullLogger.Instance);

        Assert.Collection(router.Configured,
            free => Assert.Equal("provider/free", free.Id),
            paid => Assert.Equal("provider/paid", paid.Id),
            model => Assert.Equal("ai:provider/thinking", model.Id));

        Assert.Equal("paid:hello:en:de", await router.TranslateAsync("provider/paid", "hello", "en", "de", default));
        Assert.Equal("AI translation", await router.TranslateAsync("ai:provider/thinking", "hello", null, "de", default));
        Assert.Contains("German", thinking.Instructions);
        Assert.Null(ordinary.Instructions);

        provider.PaidConfigured = false;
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

        public bool PaidConfigured { get; set; }

        public IReadOnlyList<string> GetConfiguredMethodIds() =>
            PaidConfigured ? ["free", "paid"] : ["free"];

        public Task<string> TranslateAsync(string methodId, string text, string? langFrom, string langTo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult($"{methodId}:{text}:{langFrom}:{langTo}");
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

using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.ArtificialIntelligence;
using SkyCD.SDK.ArtificialIntelligence.Models;
using SkyCD.SDK.Localization.AutomaticTranslation;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class AutomaticTranslationRouterTests
{
    [Fact]
    public async Task RoutesConfiguredMethodsWithoutAddingBuiltInAiRoutes()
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
                MinHostVersion = new NuGetVersion(3, 0, 0),
                Capabilities = [provider, thinking, ordinary]
            }
        ];
        var router = new PluginAutomaticTranslationServices(() => active, NullLogger.Instance);

        Assert.Collection(router.Configured,
            free =>
            {
                Assert.Equal("provider/free", free.Id);
                Assert.Equal(provider.Icon, free.Icon);
            },
            paid =>
            {
                Assert.Equal("provider/paid", paid.Id);
                Assert.Equal(provider.PaidIcon, paid.Icon);
            });

        Assert.Equal("paid:hello:en:de", await router.TranslateAsync("provider/paid", "hello", "en", "de", default));
        await Assert.ThrowsAsync<AutomaticTranslatorUnavailableException>(
            () => router.TranslateAsync("ai:provider/thinking", "hello", null, "de", default));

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
        public byte[] Icon { get; } = [1];
        public byte[] PaidIcon { get; } = [2];
        public IReadOnlyList<AutomaticTranslationMethod> Methods =>
            [new("free", "Free"), new("paid", "Paid") { Icon = PaidIcon }];

        public bool PaidConfigured { get; set; }

        public IReadOnlyList<string> ConfiguredMethodIds =>
            PaidConfigured ? ["free", "paid"] : ["free"];

        public Task<string> TranslateAsync(string methodId, string text, string? langFrom, string langTo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult($"{methodId}:{text}:{langFrom}:{langTo}");
    }

    private sealed class AiProvider(bool isThinking) : IArtifactIntelligentServicesProviderCapability, IArtificialIntelligenceService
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

        public Task<AIResponse> AskAsync(string text, string? instructions = null, AttachedFile[]? files = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new AIResponse("AI translation"));
    }
}

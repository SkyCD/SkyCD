using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.ArtificialIntelligence;
using SkyCD.SDK.ArtificialIntelligence.Models;
using SkyCD.SDK.ArtificialIntelligence.Exceptions;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class PluginAIServicesTests
{
    [Fact]
    public async Task RoutesExplicitMediaToTheSelectedServiceAndReflectsProviderRemoval()
    {
        var first = new RecordingProvider();
        var second = new RecordingProvider { IsThinking = true, ContextWindow = 3_000_000_000L };
        DiscoveredPlugin[] active = [Plugin("first", first), Plugin("second", second)];
        var catalog = new PluginAIServices(() => active, NullLogger.Instance);
        var services = catalog.AvailableServices;
        const string firstId = "first/shared%2Fmodel";
        const string secondId = "second/shared%2Fmodel";
        Assert.Equal([firstId, secondId], services.Keys);
        Assert.Null(services[firstId].IsThinking);
        Assert.Equal(0L, services[firstId].ContextWindow);
        Assert.True(services[secondId].IsThinking);
        Assert.Equal(3_000_000_000L, services[secondId].ContextWindow);
        var image = new AttachedFile("image/png", new byte[] { 1, 2, 3 });

        var result = await catalog.AskAsync(secondId, "A photo", "Describe this image.", [image]);

        Assert.Equal("Image description", result.Text);
        Assert.Null(first.Files);
        Assert.Same(image, Assert.Single(second.Files!));

        active = [active[0]];
        Assert.Single(catalog.AvailableServices);
        Assert.Throws<AiTargetUnavailableException>(() => { _ = catalog.AskAsync(secondId, "stale"); });
        Assert.Throws<AiTargetUnavailableException>(() => { _ = services[secondId].AskAsync("stale"); });
    }

    private static DiscoveredPlugin Plugin(string id, IArtifactIntelligentServicesProviderCapability capability) => new()
    {
        Id = id,
        Name = id,
        FileName = id + ".dll",
        Version = new Version(1, 0),
        MinHostVersion = new NuGetVersion(3, 0, 0),
        Capabilities = [capability]
    };

    private sealed class RecordingProvider : IArtifactIntelligentServicesProviderCapability, IArtificialIntelligenceService
    {
        public IReadOnlyList<IArtificialIntelligenceService> AvailableAIServiceProviders => [this];

        public string Id => "shared/model";
        public string Name => "Model";
        public string Model => "model";
        public AIReasoningLevel Reasoning => AIReasoningLevel.None;
        public bool? IsThinking { get; init; }
        public long ContextWindow { get; init; }
        public byte[] Icon => [];
        public string ProcessingLocation => "Local server";
        public IReadOnlyList<string> AttachmentMediaTypes => ["image/png"];

        public AttachedFile[]? Files { get; private set; }

        public Task<AIResponse> AskAsync(string text, string? instructions = null, AttachedFile[]? files = null,
            CancellationToken cancellationToken = default)
        {
            Files = files;
            return Task.FromResult(new AIResponse("Image description"));
        }
    }
}

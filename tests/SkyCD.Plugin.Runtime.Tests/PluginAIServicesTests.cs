using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class PluginAIServicesTests
{
    [Fact]
    public async Task RoutesExplicitMediaToTheSelectedServiceAndReflectsProviderRemoval()
    {
        var first = new RecordingProvider();
        var second = new RecordingProvider();
        DiscoveredPlugin[] active = [Plugin("first", first), Plugin("second", second)];
        var catalog = new PluginAIServices(() => active, NullLogger.Instance);
        var services = catalog.AvailableAIServiceProviders;
        Assert.Equal(["first/shared%2Fmodel", "second/shared%2Fmodel"], services.Select(service => service.Id));
        var image = new AttachedFile("image/png", new byte[] { 1, 2, 3 });

        var result = await services[1].AskAsync("A photo", "Describe this image.", [image]);

        Assert.Equal("Image description", result.Text);
        Assert.Null(first.Files);
        Assert.Same(image, Assert.Single(second.Files!));

        active = [active[0]];
        Assert.Single(catalog.AvailableAIServiceProviders);
        var unavailable = Assert.Throws<AiGenerationException>(() => { _ = services[1].AskAsync("stale"); });
        Assert.Equal(AiFailureKind.TargetUnavailable, unavailable.Kind);
    }

    private static DiscoveredPlugin Plugin(string id, IArtifactIntelligentServicesProvider capability) => new()
    {
        Id = id,
        Name = id,
        FileName = id + ".dll",
        Version = new Version(1, 0),
        MinHostVersion = new Version(3, 0),
        Capabilities = [capability]
    };

    private sealed class RecordingProvider : IArtifactIntelligentServicesProvider, IAIService
    {
        public IReadOnlyList<IAIService> AvailableAIServiceProviders => [this];

        public string Id => "shared/model";
        public string Name => "Model";
        public string Model => "model";
        public AIReasoningLevel Reasoning => AIReasoningLevel.None;
        public byte[] Icon => [];
        public string ProcessingDestination => "Local server";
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Ai;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class PluginAiGenerationApiTests
{
    [Fact]
    public async Task RoutesExplicitMediaToTheSelectedProviderAndHonorsProviderRemoval()
    {
        var first = new RecordingProvider();
        var second = new RecordingProvider();
        DiscoveredPlugin[] active = [Plugin("first", first), Plugin("second", second)];
        var api = new PluginAiGenerationApi(() => active, NullLogger.Instance);
        var targets = api.GetTargets();
        Assert.Equal(["first/shared%2Fmodel", "second/shared%2Fmodel"], targets.Select(target => target.Id));
        var image = new AiContent.Binary("image/png", new byte[] { 1, 2, 3 });
        var request = new AiGenerationRequest(targets[1].Id, "Describe this image.", [image], ["text/plain"]);

        var result = await api.GenerateAsync(request);

        Assert.Equal(new AiContent.Text("Image description"), Assert.Single(result));
        Assert.Null(first.Request);
        Assert.NotNull(second.Request);
        Assert.Equal("shared/model", second.Request.TargetId);
        Assert.Same(image, Assert.Single(second.Request.Input));

        active = [active[0]];
        Assert.Single(api.GetTargets());
        Assert.Throws<AiTargetUnavailableException>(() => { _ = api.GenerateAsync(request); });
    }

    private static DiscoveredPlugin Plugin(string id, IAiGenerationCapability capability) => new()
    {
        Id = id,
        Name = id,
        FileName = id + ".dll",
        Version = new Version(1, 0),
        MinHostVersion = new Version(3, 0),
        Capabilities = [capability]
    };

    private sealed class RecordingProvider : IAiGenerationCapability
    {
        public AiGenerationRequest? Request { get; private set; }

        public IReadOnlyList<AiGenerationTarget> GetTargets() =>
            [new("shared/model", "Model", "Local server", ["image/png"], ["text/plain"])];

        public Task<IReadOnlyList<AiContent>> GenerateAsync(AiGenerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult<IReadOnlyList<AiContent>>([new AiContent.Text("Image description")]);
        }
    }
}

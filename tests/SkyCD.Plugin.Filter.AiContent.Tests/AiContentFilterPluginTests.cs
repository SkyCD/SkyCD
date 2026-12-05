using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Filter.AiContent.Contracts;
using SkyCD.SDK.Capabilities.AiText;
using Xunit;

namespace SkyCD.Plugin.Filter.AiContent.Tests;

public class AiContentFilterPluginTests
{
    private static AiContentFilterQuery Query(string prompt = "", string targetId = "") =>
        new("photo.png", null, 12, "image/png", prompt, targetId);

    private static AiContentFilterPlugin ConfiguredPlugin(FakeAiTextApi api, string prompt = "Exclude screenshots")
    {
        var plugin = new AiContentFilterPlugin();
        plugin.InitializeAiTextGeneration(api);
        plugin.ApplySettings(new Dictionary<string, string?>
        {
            ["Prompt"] = prompt,
            ["TargetId"] = "first"
        });
        return plugin;
    }

    [Fact]
    public async Task ShouldExcludeAsync_EmptyPrompt_IncludesWithoutCallingBackend()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("EXCLUDE"));
        var plugin = ConfiguredPlugin(api, prompt: "  ");

        var result = await plugin.ShouldExcludeAsync(Query());

        Assert.False(result.IsExcluded);
        Assert.False(api.Called);
    }

    [Fact]
    public async Task ShouldExcludeAsync_NoBackend_Includes()
    {
        var plugin = new AiContentFilterPlugin();
        plugin.ApplySettings(new Dictionary<string, string?> { ["Prompt"] = "Exclude screenshots" });

        var result = await plugin.ShouldExcludeAsync(Query("Exclude screenshots"));

        Assert.False(result.IsExcluded);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public async Task ShouldExcludeAsync_QueryPromptOverridesEmptySettings()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("EXCLUDE"));
        var plugin = new AiContentFilterPlugin();
        plugin.InitializeAiTextGeneration(api);

        var result = await plugin.ShouldExcludeAsync(Query("Exclude screenshots"));

        Assert.True(result.IsExcluded);
    }

    [Fact]
    public async Task ShouldExcludeAsync_ExcludeVerdict_Excludes()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("EXCLUDE"));
        var plugin = ConfiguredPlugin(api);

        var result = await plugin.ShouldExcludeAsync(Query());

        Assert.True(result.IsExcluded);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public async Task ShouldExcludeAsync_IncludeVerdict_Includes()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("include this one"));
        var plugin = ConfiguredPlugin(api);

        var result = await plugin.ShouldExcludeAsync(Query());

        Assert.False(result.IsExcluded);
    }

    [Fact]
    public async Task ShouldExcludeAsync_UnrecognizedVerdict_FailsOpen()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("maybe later"));
        var plugin = ConfiguredPlugin(api);

        var result = await plugin.ShouldExcludeAsync(Query());

        Assert.False(result.IsExcluded);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public async Task ShouldExcludeAsync_BackendError_FailsOpen()
    {
        var api = new FakeAiTextApi(_ => Task.FromException<string>(new InvalidOperationException("down")));
        var plugin = ConfiguredPlugin(api);

        var result = await plugin.ShouldExcludeAsync(Query());

        Assert.False(result.IsExcluded);
    }

    [Fact]
    public async Task ShouldExcludeAsync_UnknownTarget_FallsBackToFirst()
    {
        var api = new FakeAiTextApi(request => Task.FromResult("INCLUDE " + request.TargetId));
        var plugin = ConfiguredPlugin(api, prompt: "Exclude screenshots");

        var result = await plugin.ShouldExcludeAsync(Query(targetId: "missing"));

        Assert.False(result.IsExcluded);
        Assert.Equal("first", api.LastTargetId);
    }

    [Fact]
    public async Task ShouldExcludeAsync_CancelledToken_Propagates()
    {
        var api = new FakeAiTextApi(_ => Task.FromResult("EXCLUDE"));
        var plugin = ConfiguredPlugin(api);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            plugin.ShouldExcludeAsync(Query(), new CancellationToken(canceled: true)));
        Assert.False(api.Called);
    }

    [Fact]
    public void IsConfigured_RequiresPromptAndBackendWithTargets()
    {
        var plugin = new AiContentFilterPlugin();
        Assert.False(plugin.IsConfigured);

        plugin.ApplySettings(new Dictionary<string, string?> { ["Prompt"] = "Exclude screenshots" });
        Assert.False(plugin.IsConfigured);

        plugin.InitializeAiTextGeneration(new FakeAiTextApi(_ => Task.FromResult("INCLUDE")));
        Assert.True(plugin.IsConfigured);

        plugin.InitializeAiTextGeneration(new FakeAiTextApi([], _ => Task.FromResult("INCLUDE")));
        Assert.False(plugin.IsConfigured);
    }

    [Fact]
    public async Task ConfigurationRoundTrip_PersistsPromptAndTarget()
    {
        var plugin = new AiContentFilterPlugin();
        plugin.InitializeAiTextGeneration(new FakeAiTextApi(_ => Task.FromResult("INCLUDE")));

        using var page = await plugin.CreatePageAsync(
            new SkyCD.SDK.Capabilities.Configuration.PluginConfigurationRequest
            {
                ConfigurationId = "aicontent-filter",
                CurrentSettings = new Dictionary<string, string?>
                {
                    ["Prompt"] = "Exclude screenshots",
                    ["TargetId"] = "first"
                }
            });
        var accepted = await page.AcceptAsync(CancellationToken.None);

        Assert.True(accepted.Success);
        Assert.Equal("Exclude screenshots", accepted.Settings["Prompt"]);
        Assert.Equal("first", accepted.Settings["TargetId"]);
        Assert.True(plugin.IsConfigured);
    }

    private sealed class FakeAiTextApi : IAiTextGenerationApi
    {
        private readonly IReadOnlyList<AiTextTarget> targets;
        private readonly Func<AiTextRequest, Task<string>> generate;

        public FakeAiTextApi(Func<AiTextRequest, Task<string>> generate)
            : this([new AiTextTarget("first", "First target", "local-inference")], generate)
        {
        }

        public FakeAiTextApi(IReadOnlyList<AiTextTarget> targets, Func<AiTextRequest, Task<string>> generate)
        {
            this.targets = targets;
            this.generate = generate;
        }

        public bool Called { get; private set; }

        public string? LastTargetId { get; private set; }

        public IReadOnlyList<AiTextTarget> GetTargets() => targets;

        public Task<string> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
        {
            Called = true;
            LastTargetId = request.TargetId;
            return generate(request);
        }
    }
}

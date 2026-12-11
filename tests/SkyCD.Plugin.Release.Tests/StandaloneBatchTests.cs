using System.Net;
using System.Net.Http.Json;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class StandaloneBatchTests
{
    [Theory]
    [InlineData("tests/sample.txt", "1.0.0", "Skipped SkyCD/SkyCD.Plugin.Test.Sample: no package changes since v1.0.0")]
    [InlineData("src/sample.txt", "1.0.0", "Would release SkyCD/SkyCD.Plugin.Test.Sample v1.1.0")]
    [InlineData("src/sample.txt", "1.1.0-alpha.1", "Skipped SkyCD/SkyCD.Plugin.Test.Sample: 1.1.0-alpha.1 is a prerelease version")]
    public async Task DryRunUsesPublishedBaselineWithoutMakingGitHubWrites(string changedPath, string version, string expected)
    {
        const string package = "SkyCD.Plugin.Test.Sample";
        using var repository = new StandaloneBatchWorkspace();
        var commands = new CommandRunner();
        void Git(params string[] args) => commands.Run("git", repository.Root, true, args);
        Git("init", "--quiet", "--initial-branch=main");
        Git("config", "user.name", "Release tests");
        Git("config", "user.email", "release-tests@example.invalid");
        File.WriteAllText(Path.Combine(repository.Root, $"{package}.csproj"),
            $"<Project><PropertyGroup><Version>{version}</Version></PropertyGroup></Project>");
        Git("add", ".");
        Git("-c", "commit.gpgsign=false", "commit", "-qm", "Initial");
        Git("tag", "v1.0.0");
        var changed = Path.Combine(repository.Root, changedPath);
        Directory.CreateDirectory(Path.GetDirectoryName(changed)!);
        File.WriteAllText(changed, "Change since publication.");
        Git("add", ".");
        Git("-c", "commit.gpgsign=false", "commit", "-qm", "Change");

        using var handler = new ReadOnlyGitHub(package, repository.Root);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") };
        var result = await new StandaloneBatch(commands, http).ReleaseAsync($"SkyCD/{package}", dryRun: true);
        Assert.Equal(expected, result);
    }

    private sealed class ReadOnlyGitHub(string package, string root) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var path = request.RequestUri!.AbsolutePath;
            object payload;
            if (path.EndsWith("/pulls", StringComparison.Ordinal))
            {
                payload = Array.Empty<object>();
            }
            else if (path.EndsWith("/releases", StringComparison.Ordinal))
            {
                payload = new[]
                {
                    new { tag_name = "v1.0.0", draft = false, prerelease = false, assets = new[] { new { name = $"{package}.1.0.0.nupkg" } } },
                };
            }
            else
            {
                Assert.Equal($"/repos/SkyCD/{package}", path);
                payload = new { name = package, default_branch = "main", clone_url = new Uri(root).AbsoluteUri, archived = false, fork = false, disabled = false, @private = false };
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(payload) });
        }
    }
}

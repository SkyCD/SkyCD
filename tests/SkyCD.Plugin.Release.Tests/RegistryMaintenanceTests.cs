using System.IO.Compression;
using System.Text.Json;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class RegistryMaintenanceTests : IDisposable
{
    private const string Repository = "SkyCD/SkyCD.Plugin.Example";
    private const string PackageId = "SkyCD.Plugin.Example";
    private const string Mapping = """[{"oldVersion":"3.0.1.1","newVersion":"3.0.0-alpha.2.1","tag":"v3.0.0-alpha.2"},{"oldVersion":"3.0.2","newVersion":"3.0.0-alpha.3","tag":"v3.0.0-alpha.3"}]""";
    private readonly string root = Directory.CreateTempSubdirectory("registry-maintenance-tests-").FullName;
    private readonly Dictionary<string, string> environment = new()
    {
        ["GITHUB_REPOSITORY"] = Repository,
        ["GITHUB_EVENT_NAME"] = "workflow_dispatch",
        ["GITHUB_REF_NAME"] = "main",
    };

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"oldVersion":"3.0.1","newVersion":"3.0.1","tag":"v3.0.1"}]""")]
    [InlineData("""[{"oldVersion":"3.0.1","newVersion":"3.0.0-alpha.1","tag":"v3.0.0-alpha.2"}]""")]
    public void RejectsInvalidReplacementMappings(string input) =>
        Assert.Throws<InvalidDataException>(() => RegistryMaintenance.Parse(input));

    [Fact]
    public async Task CleanupVerifiesEveryReplacementBeforeDeleting()
    {
        var registry = new Registry();
        var commands = new Commands(registry);
        var workflow = new RegistryMaintenance(new(environment, root), commands, new GitHub(), registry);
        registry.Digests["3.0.0-alpha.2.1"] = commands.Digest;
        await Assert.ThrowsAsync<InvalidDataException>(() => workflow.ExecuteAsync("cleanup", Mapping));
        Assert.Empty(commands.Deleted);
        registry.Digests["3.0.0-alpha.3"] = commands.Digest;
        await workflow.ExecuteAsync("cleanup", Mapping);
        Assert.Equal([11L, 12L], commands.Deleted);
        await workflow.ExecuteAsync("cleanup", Mapping);
        Assert.Equal([11L, 12L], commands.Deleted);
    }

    [Fact]
    public async Task NonDefaultBranchCannotChangeRegistry()
    {
        environment["GITHUB_REF_NAME"] = "feature";
        var registry = new Registry();
        var commands = new Commands(registry);
        await Assert.ThrowsAsync<InvalidDataException>(() => new RegistryMaintenance(new(environment, root), commands, new GitHub(), registry).ExecuteAsync("cleanup", Mapping));
        Assert.Empty(commands.Deleted);
    }

    [Fact]
    public async Task PublishMirrorsExactExistingAssetWithoutDeletingOldVersion()
    {
        const string version = "3.0.0-alpha.3";
        var package = Path.Combine(root, $"{PackageId}.{version}.nupkg");
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry(PackageId + ".nuspec").Open()))
            writer.Write($"<package><metadata><id>{PackageId}</id><version>{version}</version></metadata></package>");
        var registry = new Registry();
        var commands = new Commands(registry) { Digest = PackageInspector.Digest(package) };
        var workflow = new RegistryMaintenance(new(environment, root), commands, new GitHub { Source = package }, registry);
        await workflow.ExecuteAsync("publish", """[{"oldVersion":"3.0.2","newVersion":"3.0.0-alpha.3","tag":"v3.0.0-alpha.3"}]""");
        Assert.Equal(commands.Digest, registry.Digests[version]);
        Assert.Empty(commands.Deleted);
        Assert.Equal(1, commands.Pushes);
    }

    public void Dispose() => Directory.Delete(root, true);

    private sealed class Registry : INuGetRegistryClient
    {
        public Dictionary<string, string> Digests { get; } = [];
        public Task<string?> GetPackageDigestAsync(string packageId, string version) => Task.FromResult(Digests.GetValueOrDefault(version));
    }

    private sealed class GitHub : IGitHubReleaseClient
    {
        public string? Source { get; init; }
        public Task<ReleaseInfo?> GetAsync(string tag) => throw new InvalidOperationException();
        public string Download(string tag, string filename, string directory)
        {
            var destination = Path.Combine(directory, filename);
            File.Copy(Source!, destination);
            return destination;
        }
        public void Create(string tag, string package) => throw new InvalidOperationException();
        public void Upload(string tag, string package) => throw new InvalidOperationException();
    }

    private sealed class Commands(Registry registry) : ICommandRunner
    {
        private readonly Dictionary<string, long> versions = new() { ["3.0.1.1"] = 11, ["3.0.2"] = 12, ["3.0.0-alpha.2.1"] = 13, ["3.0.0-alpha.3"] = 14 };
        public string Digest { get; init; } = new('a', 64);
        public List<long> Deleted { get; } = [];
        public int Pushes { get; private set; }

        public string Run(string executable, string workingDirectory, bool capture, params string[] arguments)
        {
            if (executable == "dotnet")
            {
                Pushes++;
                registry.Digests["3.0.0-alpha.3"] = PackageInspector.Digest(arguments[2]);
                return "";
            }
            var path = arguments[^1];
            if (arguments.Contains("DELETE"))
            {
                var id = long.Parse(path.Split('/')[^1]);
                Deleted.Add(id);
                versions.Remove(versions.Single(pair => pair.Value == id).Key);
                return "";
            }
            if (path.Contains("/releases/tags/"))
            {
                var tag = path.Split('/')[^1];
                var version = tag == "v3.0.0-alpha.2" ? "3.0.0-alpha.2.1" : tag[1..];
                return JsonSerializer.Serialize(new { draft = false, tag_name = tag, assets = new[] { new { name = $"{PackageId}.{version}.nupkg", state = "uploaded", digest = "sha256:" + Digest } } });
            }
            if (path.Contains("/versions?"))
                return JsonSerializer.Serialize(new[] { versions.Select(pair => new { name = pair.Key, id = pair.Value }) });
            return JsonSerializer.Serialize(new { repository = new { full_name = Repository } });
        }
    }
}

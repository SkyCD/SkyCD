using System.IO.Compression;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class ReleaseWorkflowTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("release-tests-").FullName;
    private readonly Dictionary<string, string> environment = new()
    {
        ["GITHUB_REPOSITORY"] = "SkyCD/Example.Plugin",
        ["PLUGIN_PUBLISH"] = "true",
        ["GITHUB_EVENT_NAME"] = "push",
        ["GITHUB_REF_TYPE"] = "tag",
        ["GITHUB_REF_NAME"] = "v1.2.3",
    };
    private ReleaseOptions Options => new(environment, root);
    private string Package(string? extra = null, string version = "1.2.3")
    {
        var path = Path.Combine(root, "Example.Plugin.1.2.3.nupkg");
        File.Delete(path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry("Example.Plugin.nuspec", CompressionLevel.NoCompression).Open()))
            writer.Write($"<package><metadata><id>Example.Plugin</id><version>{version}</version></metadata></package>");
        using (var writer = new StreamWriter(archive.CreateEntry(extra ?? "lib/net10.0/Example.Plugin.dll", CompressionLevel.NoCompression).Open()))
            writer.Write(extra ?? "managed-payload");
        return path;
    }
    private void Manifest(string package) => ReleaseWorkflow.WriteManifest(root,
        new("Example.Plugin", "1.2.3", "v1.2.3", Path.GetFileName(package), PackageInspector.Digest(package), true, "SkyCD/Example.Plugin"));

    [Theory]
    [InlineData("pull_request")]
    [InlineData("pull_request_target")]
    [InlineData("merge_group")]
    [InlineData("workflow_run")]
    [InlineData("release")]
    public void UntrustedEventsCannotPublish(string name)
    {
        environment["GITHUB_EVENT_NAME"] = name;
        Assert.False(Options.PublicationAllowed);
    }

    [Fact]
    public async Task DisabledPublicationNeverWrites()
    {
        Manifest(Package());
        environment["PLUGIN_PUBLISH"] = "false";
        var commands = new Commands();
        var github = new GitHub();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseWorkflow(Options, commands, github, new Registry()).PublishAsync());
        Assert.Empty(commands.Calls);
        Assert.Empty(github.Writes);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("lib\\..\\escape")]
    [InlineData("C:/escape")]
    public void UnsafeArchivePathsFail(string path) => Assert.Throws<InvalidDataException>(() => PackageInspector.Inspect(Package(path), "Example.Plugin", "1.2.3"));

    [Fact]
    public void IdentityMismatchFails() => Assert.Throws<InvalidDataException>(() => PackageInspector.Inspect(Package(version: "1.2.4"), "Example.Plugin", "1.2.3"));

    [Fact]
    public async Task MirrorRequiresExistingAsset()
    {
        var package = Package();
        var destination = Directory.CreateDirectory(Path.Combine(root, "selected")).FullName;
        var github = new GitHub { Source = package, Existing = new(false, [Path.GetFileName(package)]) };
        var workflow = new ReleaseWorkflow(Options, new Commands(), github, new Registry());
        var selected = await workflow.SelectPackageAsync("v1.2.3", package, destination, true);
        Assert.Equal(File.ReadAllBytes(package), File.ReadAllBytes(selected));
        github.Existing = null;
        await Assert.ThrowsAsync<InvalidDataException>(() => workflow.SelectPackageAsync("v1.2.3", package, destination, true));
    }

    [Theory]
    [InlineData(false, false, "create")]
    [InlineData(true, false, "upload")]
    [InlineData(true, true, "")]
    public async Task PublicationUsesNonOverwritingOperations(bool exists, bool asset, string operation)
    {
        var package = Package();
        Manifest(package);
        var github = new GitHub { Source = package, Existing = exists ? new(false, asset ? [Path.GetFileName(package)] : []) : null };
        var commands = new Commands();
        await new ReleaseWorkflow(Options, commands, github, new Registry()).PublishAsync();
        Assert.Single(commands.Calls);
        Assert.DoesNotContain("--skip-duplicate", commands.Calls[0]);
        Assert.Equal(operation.Length == 0 ? [] : new[] { operation }, github.Writes);
    }

    [Fact]
    public async Task ExistingRegistryMustMatch()
    {
        var package = Package();
        Manifest(package);
        var commands = new Commands();
        var github = new GitHub { Source = package, Existing = new(false, [Path.GetFileName(package)]) };
        var registry = new Registry { Digest = PackageInspector.Digest(package) };
        var workflow = new ReleaseWorkflow(Options, commands, github, registry);
        await workflow.PublishAsync();
        Assert.Empty(commands.Calls);
        registry.Digest = "different";
        await Assert.ThrowsAsync<InvalidDataException>(workflow.PublishAsync);
        Assert.Empty(commands.Calls);
        Assert.Empty(github.Writes);
    }

    [Fact]
    public async Task VerifyRunsHookOnlyAfterIntegrityCheck()
    {
        var package = Package();
        Manifest(package);
        File.WriteAllText(Path.Combine(root, "check.ps1"), "");
        environment["PLUGIN_PACKAGE_CHECK_SCRIPT"] = "check.ps1";
        environment["PLUGIN_ARTIFACT_DIRECTORY"] = root;
        var commands = new Commands();
        var workflow = new ReleaseWorkflow(Options, commands, new GitHub(), new Registry());
        await workflow.VerifyAsync();
        Assert.Contains(package, Assert.Single(commands.Calls));
        File.AppendAllText(package, "changed");
        await Assert.ThrowsAsync<InvalidDataException>(workflow.VerifyAsync);
        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task SelectedPackageWithDuplicatedNativeDirectoriesCannotVerifyOrPublish()
    {
        var package = Package("lib/net10.0/runtimes/linux-x64/native/linux-x64/native/libSkiaSharp.so");
        Manifest(package);
        environment["PLUGIN_ARTIFACT_DIRECTORY"] = root;
        environment["PLUGIN_PACKAGE_CHECK_SCRIPT"] = "absent-from-historical-tag.ps1";
        var commands = new Commands();
        var github = new GitHub();
        var workflow = new ReleaseWorkflow(Options, commands, github, new Registry());

        var verification = await Assert.ThrowsAsync<InvalidDataException>(workflow.VerifyAsync);
        var publication = await Assert.ThrowsAsync<InvalidDataException>(workflow.PublishAsync);

        Assert.Contains("duplicated RID/native directory", verification.Message);
        Assert.Contains("duplicated RID/native directory", publication.Message);
        Assert.Empty(commands.Calls);
        Assert.Empty(github.Writes);
    }

    [Fact]
    public async Task TrustedNativeValidationChecksSelectedArtifactBeforeLocalHook()
    {
        var package = Package();
        Manifest(package);
        environment["PLUGIN_ARTIFACT_DIRECTORY"] = root;
        environment["PLUGIN_NATIVE_PACKAGE_CHECK"] = "video-windows-x64";
        environment["PLUGIN_PACKAGE_CHECK_SCRIPT"] = "absent-from-historical-tag.ps1";
        var commands = new Commands();
        var workflow = new ReleaseWorkflow(Options, commands, new GitHub(), new Registry());
        var error = await Assert.ThrowsAsync<InvalidDataException>(workflow.VerifyAsync);
        Assert.Contains("decoder", error.Message);
        Assert.Empty(commands.Calls);
        // Historical tags need no local script when using only the trusted validator.
        environment["PLUGIN_PACKAGE_CHECK_SCRIPT"] = "";
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Update))
        {
            archive.CreateEntry("lib/net10.0/runtimes/win-x64/native/OpenCvSharpExtern.dll");
            archive.CreateEntry("lib/net10.0/runtimes/win-x64/native/opencv_videoio_ffmpeg4130_64.dll");
        }
        Manifest(package);
        await workflow.VerifyAsync();
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task PluginBuildRunsWithAuxiliaryTests()
    {
        File.WriteAllText(Path.Combine(root, "Example.Plugin.csproj"), "");
        Directory.CreateDirectory(Path.Combine(root, "tests"));
        File.WriteAllText(Path.Combine(root, "tests", "Auxiliary.Tests.csproj"), "");
        var commands = new Commands();
        await new ReleaseWorkflow(Options, commands, new GitHub(), new Registry()).TestAsync();
        Assert.Contains(commands.Calls, call => call[0] == "build" && call[1].EndsWith("Example.Plugin.csproj"));
    }

    [Fact]
    public void VersionsAndLocalPathsAreValidated()
    {
        environment["PLUGIN_VERSION"] = "1.2.4";
        Assert.Throws<InvalidDataException>(() => Options.ReleaseTag);
        Assert.Throws<InvalidDataException>(() => Options.LocalPath("../escape.ps1"));
    }

    [Fact]
    public async Task DifferentReleaseAssetPreventsAllWrites()
    {
        var package = Package();
        Manifest(package);
        var previous = Path.Combine(root, "previous.nupkg");
        File.Copy(package, previous);
        File.AppendAllText(previous, "different");
        var github = new GitHub { Source = previous, Existing = new(false, [Path.GetFileName(package)]) };
        var commands = new Commands();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseWorkflow(Options, commands, github, new Registry()).PublishAsync());
        Assert.Empty(commands.Calls);
        Assert.Empty(github.Writes);
    }

    [Fact]
    public void TamperedZipPayloadFailsCrcVerification()
    {
        var package = Package();
        var bytes = File.ReadAllBytes(package);
        var payloadOffset = bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("managed-payload"));
        Assert.True(payloadOffset >= 0);
        bytes[payloadOffset] ^= 0x01;
        File.WriteAllBytes(package, bytes);
        Assert.Throws<InvalidDataException>(() => PackageInspector.Inspect(package, "Example.Plugin", "1.2.3"));
    }

    public void Dispose() => Directory.Delete(root, true);
    private sealed class Commands : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public string Run(string executable, string workingDirectory, bool capture, params string[] arguments) { Calls.Add(arguments); return ""; }
    }
    private sealed class GitHub : IGitHubReleaseClient
    {
        public string Source { get; init; } = "";
        public ReleaseInfo? Existing { get; set; }
        public List<string> Writes { get; } = [];
        public Task<ReleaseInfo?> GetAsync(string tag) => Task.FromResult(Existing);
        public string Download(string tag, string filename, string directory) { var target = Path.Combine(directory, filename); File.Copy(Source, target); return target; }
        public void Create(string tag, string package) => Writes.Add("create");
        public void Upload(string tag, string package) => Writes.Add("upload");
    }
    private sealed class Registry : INuGetRegistryClient
    {
        public string? Digest { get; set; }
        public Task<string?> GetPackageDigestAsync(string packageId, string version) => Task.FromResult(Digest);
    }
}

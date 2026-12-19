using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Tests.Installation;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

[assembly: RequiresRuntime(RuntimeKind.NodeJs, "91.0")]

namespace SkyCD.Plugin.Runtime.Tests.ExternalRuntimes;

public sealed class ExternalRuntimeServiceTests
{
    [Fact]
    public async Task VerifiedNodeIsPublishedOnceAndCanBeRemoved()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var feed = new NodeFeed(checksumMatches: true);
        using var http = new HttpClient(feed);
        var service = new ExternalRuntimeService(workspace.Root, http);
        var installations = await Task.WhenAll(
            service.ResolveRuntimePathAsync(RuntimeKind.NodeJs, new Version(91, 0)),
            service.ResolveRuntimePathAsync(RuntimeKind.NodeJs, new Version(91, 0)));

        var executable = Assert.IsType<string>(installations[0]);
        Assert.Equal(executable, installations[1]);
        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal(new Version(91, 0, 0), status.Local?.Version);
        Assert.Equal(executable, await service.ResolveManagerPathAsync(RuntimeKind.NodeJs, executable));
        var args = await service.ResolveManagerArgsAsync(RuntimeKind.NodeJs, executable);
        Assert.NotNull(args);
        Assert.True(File.Exists(Assert.Single(args)));
        await service.InstallOrUpdateAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal(1, feed.ArchiveRequests);

        await service.RemoveAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.False(File.Exists(executable));
        Assert.Null((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).Local);
    }

    [Fact]
    public async Task ResolvesAndRunsUvWithHostRuntimeDefaults()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var system = workspace.CreateDirectory("system");
        var python = Path.Combine(system, "python3");
        var uv = Path.Combine(system, "uv");
        WriteExecutable(python, "python:3.14.0");
        WriteExecutable(uv, "uv 0.13.0");
        File.AppendAllText(uv, """
            if [ "$1" != "--version" ]; then
              printf '%s\n' "$@" "$UV_PYTHON" "$UV_PYTHON_DOWNLOADS" "$UV_TOOL_DIR" > invocation.txt
              exit 7
            fi
            """);
        var service = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http,
            systemDirectories: () => [system], isNativeExecutable: _ => true);

        Assert.Equal(python, await service.ResolveRuntimePathAsync(RuntimeKind.Python));
        Assert.Equal(uv, await service.ResolveManagerPathAsync(RuntimeKind.Python, python));
        var args = await service.ResolveManagerArgsAsync(RuntimeKind.Python, python);
        Assert.NotNull(args);
        Assert.Equal("--no-config", Assert.Single(args));

        var launch = Assert.IsType<RuntimeManagerLaunch>(
            await service.ResolveManagerLaunchAsync(RuntimeKind.Python, python));
        Assert.Equal(uv, launch.ExecutablePath);
        Assert.Equal("--no-config", Assert.Single(launch.PrefixArguments));
        Assert.Equal(python, launch.Environment["UV_PYTHON"]);
        Assert.Null(launch.Environment["UV_MANAGED_PYTHON"]);

        var workingDirectory = workspace.CreateDirectory("working directory");
        var toolDirectory = Path.Combine(workingDirectory, "agent tools");
        var environment = new Dictionary<string, string?>
        {
            ["UV_TOOL_DIR"] = toolDirectory,
            ["UV_PYTHON_DOWNLOADS"] = "automatic"
        };
        var exitCode = await service.RunManagerAsync(RuntimeKind.Python, python,
            ["tool", "install", "test agent"], workingDirectory, environment);
        Assert.Equal(7, exitCode);
        Assert.Equal(["--no-config", "tool", "install", "test agent", python, "never", toolDirectory],
            File.ReadAllLines(Path.Combine(workingDirectory, "invocation.txt")));
    }

    [Fact]
    public async Task RunsTheResolvedPythonDirectly()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var system = workspace.CreateDirectory("system");
        var python = Path.Combine(system, "python3");
        WriteExecutable(python, "python:3.14.0");
        File.AppendAllText(python, """
            if [ "$1" != "-I" ]; then
              printf '%s\n' "$@" "$ACP_TEST" "${PYTHONHOME-unset}" > runtime.txt
              exit 9
            fi
            """);
        WriteExecutable(Path.Combine(system, "uv"), "uv 0.13.0");
        var service = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http,
            systemDirectories: () => [system], isNativeExecutable: _ => true).ForPlugin("test");
        var path = Assert.IsType<string>(await service.ResolveRuntimePathAsync(RuntimeKind.Python));
        var directory = workspace.CreateDirectory("working directory");

        var exitCode = await service.RunRuntimeAsync(RuntimeKind.Python, path, ["script.py", "two words"], directory,
            new Dictionary<string, string?> { ["ACP_TEST"] = "passed", ["PYTHONHOME"] = "ignored" });

        Assert.Equal(9, exitCode);
        Assert.Equal(["script.py", "two words", "passed", "unset"], File.ReadAllLines(Path.Combine(directory, "runtime.txt")));
        Assert.Null(await service.RunRuntimeAsync(RuntimeKind.Python, Path.Combine(system, "other"), [], directory));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task SupervisesRuntimeUntilCleanExitOrPluginRelease(bool crashes, int expectedStarts)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var system = workspace.CreateDirectory("system");
        var python = Path.Combine(system, "python3");
        WriteExecutable(python, "python:3.14.0");
        File.AppendAllText(python, """
            if [ "$1" != "-I" ]; then
              echo started >> starts.txt
              if [ "$ACP_CRASH" = "yes" ]; then
                if [ -f crashed ]; then
                  echo ready > ready.txt
                  sleep 30
                else
                  touch crashed
                  exit 7
                fi
              fi
            fi
            """);
        WriteExecutable(Path.Combine(system, "uv"), "uv 0.13.0");
        var runtime = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http,
            systemDirectories: () => [system], isNativeExecutable: _ => true);
        var manager = runtime.ForPlugin("supervised");
        var path = Assert.IsType<string>(await manager.ResolveRuntimePathAsync(RuntimeKind.Python));
        var directory = workspace.CreateDirectory("working directory");
        var environment = new Dictionary<string, string?> { ["ACP_CRASH"] = crashes ? "yes" : "no" };

        var running = await manager.StartRuntimeServiceAsync(RuntimeKind.Python, path, ["service.py"], directory, environment);
        Assert.NotNull(running);
        await using var handle = running;
        if (crashes)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(Path.Combine(directory, "ready.txt")))
                await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
            Assert.False(handle.Completion.IsCompleted);
            await runtime.ReleasePluginAsync("supervised");
        }

        await handle.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(expectedStarts, File.ReadAllLines(Path.Combine(directory, "starts.txt")).Length);
    }

    [Fact]
    public async Task BadChecksumLeavesNoInstallationAndCanBeRetried()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var feed = new NodeFeed(checksumMatches: false);
        using var http = new HttpClient(feed);
        var service = new ExternalRuntimeService(workspace.Root, http);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.ResolveRuntimePathAsync(RuntimeKind.NodeJs, new Version(91, 0)));
        Assert.Empty(Directory.GetDirectories(Path.Combine(workspace.Root, "node")));

        feed.ChecksumMatches = true;
        var installed = await service.ResolveRuntimePathAsync(RuntimeKind.NodeJs, new Version(91, 0));
        Assert.True(File.Exists(installed));
    }

    [Fact]
    public void ReadsRuntimeDeclarationFromAssemblyWithoutExecutingPlugin()
    {
        var requirements = PluginRuntimeRequirementReader.Read(typeof(ExternalRuntimeServiceTests).Assembly.Location);
        var requirement = Assert.Single(requirements);
        Assert.Equal(new RuntimeRequirement(RuntimeKind.NodeJs, new Version(91, 0)), requirement);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersistsOwnershipAndPrunesOnlyUnusedAutomaticCopies(bool manuallyInstalled)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("database"));
        var repository = (IRepository<RuntimeUsageDocument>)new RepositoryManager(database).For<RuntimeUsageDocument>();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var root = workspace.CreateDirectory("runtimes");
        var service = new ExternalRuntimeService(root, http, repository);
        var requirement = new RuntimeRequirement(RuntimeKind.NodeJs, new Version(91, 0));
        if (manuallyInstalled) await service.InstallOrUpdateAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.True(await service.ActivatePluginAsync("one", [requirement], () =>
            Directory.Exists(Path.Combine(root, "node")), result => result, CancellationToken.None));
        Assert.True(await service.ActivatePluginAsync("two", [requirement], () => true,
            result => result, CancellationToken.None));
        await service.SetPreferredSourceAsync(RuntimeKind.NodeJs, true, CancellationToken.None);

        // A newly constructed service reads the preference and both owners from the database.
        service = new ExternalRuntimeService(root, http, repository);
        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.True(status.PreferLocal);
        Assert.Equal(new[] { "one", "two" }, status.PluginIds);
        var executable = Assert.IsType<RuntimeInstallation>(status.Local).ExecutablePath;
        await service.ReleasePluginAsync("one");
        Assert.True(File.Exists(executable));
        await service.ReleasePluginAsync("two");
        Assert.Equal(manuallyInstalled, File.Exists(executable));
        Assert.Empty((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).PluginIds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectingLocalInstallsIfNeededAndPreservesSystemOnFailure(bool validChecksum)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("database"));
        var repository = (IRepository<RuntimeUsageDocument>)new RepositoryManager(database).For<RuntimeUsageDocument>();
        using var http = new HttpClient(new NodeFeed(validChecksum));
        var system = workspace.CreateDirectory("system");
        var node = Path.Combine(system, "node");
        WriteExecutable(node, "node:90.0.0");
        var npm = Path.Combine(system, "node_modules", "npm");
        Directory.CreateDirectory(Path.Combine(npm, "bin"));
        var cli = Path.Combine(npm, "bin", "npm-cli.js");
        File.WriteAllText(cli, "throw new Error('npm must not run during discovery');");
        File.CreateSymbolicLink(Path.Combine(system, "npm"), cli);
        File.WriteAllText(Path.Combine(npm, "package.json"), """{"name":"npm","version":"10.0.0"}""");
        var service = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http, repository, () => [system], _ => true);
        var plugin = service.ForPlugin("test");

        Assert.Equal(node, await plugin.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
        Assert.Null((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).Local);
        if (!validChecksum)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                service.SetPreferredSourceAsync(RuntimeKind.NodeJs, true, CancellationToken.None));
            var failed = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
            Assert.Null(failed.Local);
            Assert.False(failed.PreferLocal);
            Assert.Equal(node, await plugin.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
            return;
        }

        await service.SetPreferredSourceAsync(RuntimeKind.NodeJs, true, CancellationToken.None);

        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal(status.Local?.ExecutablePath, await plugin.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
        Assert.Equal(new Version(91, 0, 0), status.Local?.Version);
        Assert.Equal(new Version(10, 0, 0), Assert.Single(status.SystemInstallations).ManagerVersion);
        Assert.True(status.PreferLocal);
        await service.SetPreferredSourceAsync(RuntimeKind.NodeJs, false, CancellationToken.None);
        Assert.Equal(node, await plugin.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
        await service.ReleasePluginAsync("test");
        Assert.NotNull((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).Local);
        Assert.Equal("test", Assert.Single(status.PluginIds));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsLookalikeSystemCommands(bool script)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var system = workspace.CreateDirectory("system");
        var node = Path.Combine(system, "node");
        var npm = Path.Combine(system, "node_modules", "npm");
        Directory.CreateDirectory(Path.Combine(npm, "bin"));
        var cli = Path.Combine(npm, "bin", "npm-cli.js");
        File.WriteAllText(cli, "");
        File.CreateSymbolicLink(Path.Combine(system, "npm"), cli);
        File.WriteAllText(Path.Combine(npm, "package.json"), """{"name":"npm","version":"10.0.0"}""");
        if (script)
        {
            WriteExecutable(node, "node:90.0.0");
            File.AppendAllText(node, "touch \"$(dirname \"$0\")/invoked\"\n");
        }
        else
        {
            File.CreateSymbolicLink(node, "/bin/false");
        }

        var service = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http,
            systemDirectories: () => [system]);
        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);

        Assert.Empty(status.SystemInstallations);
        Assert.False(File.Exists(Path.Combine(system, "invoked")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CatalogActivationProvisionsDeclaredRuntimeBeforeInstalling(bool validChecksum)
    {
        if (!OperatingSystem.IsLinux()) return;
        const string pluginId = "tests.runtime.assembly-plugin";
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("database"));
        var repository = (IRepository<RuntimeUsageDocument>)new RepositoryManager(database).For<RuntimeUsageDocument>();
        using var http = new HttpClient(new NodeFeed(validChecksum));
        var service = new ExternalRuntimeService(workspace.CreateDirectory("runtimes"), http, repository);
        var fixtures = new PluginPackageFixtures();
        var assembly = Path.GetFileName(typeof(ExternalRuntimeServiceTests).Assembly.Location);
        var fixture = fixtures.CreateFreshPlugin(pluginId, "1.0.0", assembly);
        using var packageFeed = new FakeNuGetFeed();
        packageFeed.AddPackage(fixture.PackageId, fixture.Version, fixtures.Build(fixture));
        var layout = new PluginInstallLayout(workspace.CreateDirectory("plugins"), workspace.CreateDirectory("staging"));
        var installer = new PluginInstallService(layout, new Version(3, 0, 0),
            NullLogger<PluginInstallService>.Instance, packageFeed,
            runtimeOptions: PluginRuntimeProfile.Options, lifecycle: new PluginInstallLifecycle(service));

        var result = await installer.InstallFreshAsync(
            new PluginPackageRequest(FakeNuGetFeed.ServiceIndexUrl, fixture.PackageId, fixture.Version));

        Assert.Equal(validChecksum, result.IsSuccess);
        if (!validChecksum) Assert.Equal(PluginInstallFailureReason.RuntimeUnavailable, result.FailureReason);
        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal(validChecksum, status.Local is not null);
        Assert.Equal(validChecksum, status.PluginIds.Length == 1);
        Assert.Equal(validChecksum, Directory.Exists(Path.Combine(layout.PluginRoot, pluginId)));
        if (!validChecksum) return;

        Assert.True((await installer.UninstallAsync(pluginId)).IsSuccess);
        status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Null(status.Local);
        Assert.Empty(status.PluginIds);
    }

    [Fact]
    public async Task UsesLatestSystemVersionByDefaultAndRejectsSelectedCopyBelowMinimum()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("database"));
        var repository = (IRepository<RuntimeUsageDocument>)new RepositoryManager(database).For<RuntimeUsageDocument>();
        using var http = new HttpClient(new NodeFeed(checksumMatches: true));
        var newer = workspace.CreateDirectory("newer");
        var older = workspace.CreateDirectory("older");
        var alias = workspace.CreateDirectory("alias");
        var newerNode = Path.Combine(newer, "node");
        var olderNode = Path.Combine(older, "node");
        WriteExecutable(newerNode, "node:24.0.0");
        WriteExecutable(olderNode, "node:22.0.0");
        File.CreateSymbolicLink(Path.Combine(alias, "node"), newerNode);

        foreach (var directory in new[] { newer, older, alias })
        {
            var npm = Path.Combine(directory, "node_modules", "npm");
            Directory.CreateDirectory(Path.Combine(npm, "bin"));
            var cli = Path.Combine(npm, "bin", "npm-cli.js");
            File.WriteAllText(cli, "");
            File.CreateSymbolicLink(Path.Combine(directory, "npm"), cli);
            File.WriteAllText(Path.Combine(npm, "package.json"), """{"name":"npm","version":"10.0.0"}""");
        }

        var root = workspace.CreateDirectory("runtimes");
        var service = new ExternalRuntimeService(root, http, repository, () => [older, newer, alias], _ => true);
        var status = await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal([olderNode, newerNode], status.SystemInstallations.Select(system => system.Installation.ExecutablePath));
        Assert.Equal(newerNode, status.ActiveSystemPath);

        await service.SetPreferredSystemAsync(RuntimeKind.NodeJs, olderNode, CancellationToken.None);
        service = new ExternalRuntimeService(root, http, repository, () => [older, newer, alias], _ => true);
        Assert.Equal(olderNode, (await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).ActiveSystemPath);
        Assert.Equal(olderNode, await service.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
        Assert.Null(await service.ForPlugin("test").ResolveRuntimePathAsync(RuntimeKind.NodeJs, new Version(24, 0)));
        var activated = false;
        var error = await Assert.ThrowsAsync<RuntimeVersionTooOldException>(() =>
            service.ActivatePluginAsync("test", [new RuntimeRequirement(RuntimeKind.NodeJs, new Version(24, 0))],
                () => activated = true, result => result, CancellationToken.None));
        Assert.False(activated);
        Assert.Empty((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).PluginIds);
        Assert.Contains("22.0.0", error.Message);
        Assert.Contains("24.0", error.Message);

        File.Delete(olderNode);
        Assert.Equal(newerNode, await service.ResolveRuntimePathAsync(RuntimeKind.NodeJs));
        Assert.Equal(newerNode, (await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).ActiveSystemPath);
    }

    private static void WriteExecutable(string path, string version)
    {
        File.WriteAllText(path, $"#!/bin/sh\necho {version}\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private sealed class NodeFeed(bool checksumMatches) : HttpMessageHandler
    {
        private static readonly string Platform = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "linux-arm64" : "linux-x64";
        private static readonly string Folder = $"node-v91.0.0-{Platform}";
        private static readonly byte[] Archive = CreateArchive();

        public bool ChecksumMatches { get; set; } = checksumMatches;
        public int ArchiveRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            HttpContent content;
            switch (Path.GetFileName(request.RequestUri!.AbsolutePath))
            {
                case "index.json":
                    content = new StringContent($$"""[{"version":"v92.0.0-rc.1","files":["{{Platform}}"]},{"version":"v91.0.0","lts":false,"files":["{{Platform}}"]}]""");
                    break;
                case "SHASUMS256.txt":
                    var digest = ChecksumMatches ? Convert.ToHexString(SHA256.HashData(Archive)) : new string('0', 64);
                    content = new StringContent($"{digest}  {Folder}.tar.gz\n");
                    break;
                default:
                    ArchiveRequests++;
                    content = new ByteArrayContent(Archive);
                    break;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }

        private static byte[] CreateArchive()
        {
            using var output = new MemoryStream();
            using (var compression = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
            using (var tar = new TarWriter(compression))
            {
                using var node = new MemoryStream(Encoding.UTF8.GetBytes("#!/bin/sh\necho node:91.0.0\n"));
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{Folder}/bin/node")
                {
                    DataStream = node,
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                });
                using var npm = new MemoryStream([]);
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{Folder}/lib/node_modules/npm/bin/npm-cli.js")
                {
                    DataStream = npm
                });
            }

            return output.ToArray();
        }
    }
}

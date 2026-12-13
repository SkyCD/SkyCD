using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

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
            service.ResolveAsync(RuntimeKind.NodeJs, new Version(91, 0), new Version(92, 0)),
            service.ResolveAsync(RuntimeKind.NodeJs, new Version(91, 0), new Version(92, 0)));

        var installation = installations[0];
        Assert.Equal(installation.ExecutablePath, installations[1].ExecutablePath);
        Assert.Equal(new Version(91, 0, 0), installation.Version);
        Assert.True(File.Exists(Assert.Single(installation.PackageManagerArguments)));
        await service.InstallOrUpdateAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.Equal(1, feed.ArchiveRequests);

        await service.RemoveAsync(RuntimeKind.NodeJs, CancellationToken.None);
        Assert.False(File.Exists(installation.ExecutablePath));
        Assert.Null((await service.InspectAsync(RuntimeKind.NodeJs, CancellationToken.None)).Managed);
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
            service.ResolveAsync(RuntimeKind.NodeJs, new Version(91, 0), new Version(92, 0)));
        Assert.Empty(Directory.GetDirectories(Path.Combine(workspace.Root, "node")));

        feed.ChecksumMatches = true;
        var installed = await service.ResolveAsync(RuntimeKind.NodeJs, new Version(91, 0), new Version(92, 0));
        Assert.True(File.Exists(installed.ExecutablePath));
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
                    content = new StringContent($$"""[{"version":"v91.0.0","lts":"fixture","files":["{{Platform}}"]}]""");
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
                using var node = new MemoryStream(Encoding.UTF8.GetBytes("#!/bin/sh\necho v91.0.0\n"));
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

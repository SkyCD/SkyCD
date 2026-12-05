using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Packaging;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests.Installation;

public sealed class StandalonePackageTests
{
    [Fact]
    public async Task ReleasePackageInstallsInTheHost()
    {
        var path = Environment.GetEnvironmentVariable("SKYCD_RELEASE_PLUGIN_PACKAGE");
        var version = Environment.GetEnvironmentVariable("SKYCD_RELEASE_HOST_VERSION");
        var fixture = new PluginPackageFixtures();
        var package = path is null
            ? fixture.Build(fixture.CreateFreshPlugin("skycd.plugin.slip-slice", "1.0.0"))
            : await File.ReadAllBytesAsync(path);
        using var archive = new PackageArchiveReader(new MemoryStream(package));
        var identity = archive.GetIdentity();
        using var feed = new FakeNuGetFeed();
        feed.AddPackage(identity.Id, identity.Version.ToNormalizedString(), package);
        using var workspace = new TestWorkspace();
        var layout = new PluginInstallLayout(Path.Combine(workspace.Root, "installed"),
            Path.Combine(workspace.Root, "staging"));
        var installer = new PluginInstallService(layout, Version.Parse(version ?? "3.0.0"),
            NullLogger<PluginInstallService>.Instance, feed);

        var result = await installer.InstallFreshAsync(
            new PluginPackageRequest(FakeNuGetFeed.ServiceIndexUrl, identity.Id, identity.Version.ToNormalizedString()));

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(PluginInstallOperationStatus.Installed, result.Status);
        Assert.Equal(1, feed.PackageRequests);
    }
}

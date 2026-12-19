using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Packaging;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests.Installation;

/// <summary>Installs a packaged plugin in the host, mirroring the packaged host-package CI job (issue #3119).</summary>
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
        var installer = new PluginInstallService(layout, ResolveHostVersion(version),
            NullLogger<PluginInstallService>.Instance, feed, runtimeOptions: PluginRuntimeProfile.Options);

        var result = await installer.InstallFreshAsync(
            new PluginPackageRequest(FakeNuGetFeed.ServiceIndexUrl, identity.Id, identity.Version.ToNormalizedString()));

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(PluginInstallOperationStatus.Installed, result.Status);
        Assert.Equal(1, feed.PackageRequests);
    }

    [Theory]
    [InlineData(null, "3.0.0")]
    [InlineData("", "3.0.0")]
    [InlineData("3.0", "3.0")]
    [InlineData("3.0.0", "3.0.0")]
    [InlineData("3.0.0-alpha.1", "3.0.0")]
    [InlineData("3.0.0+build.5", "3.0.0")]
    [InlineData("3.0.0-alpha.1+abcdef", "3.0.0")]
    public void HostVersion_DropsPrereleaseAndBuildSuffixes(string? version, string expected)
    {
        Assert.Equal(expected, ResolveHostVersion(version).ToString());
    }

    /// <summary>
    /// Normalizes the package version published by the CI script into the numeric version the runtime uses,
    /// because <c>HostVersionProvider</c> resolves <c>Assembly.GetName().Version</c> and never carries a suffix.
    /// </summary>
    internal static Version ResolveHostVersion(string? version)
    {
        var value = string.IsNullOrWhiteSpace(version) ? "3.0.0" : version.Trim();
        var suffix = value.IndexOfAny(['-', '+']);
        return Version.Parse(suffix < 0 ? value : value[..suffix]);
    }
}

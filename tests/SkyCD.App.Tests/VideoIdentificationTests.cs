using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Metadata.MimeTypeDetect;
using SkyCD.Plugin.Metadata.OpenSubtitles;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Metadata.OpenSubtitles")]
public sealed class VideoIdentificationTests
{
    [Fact]
    public void PluginDiscovery_ExposesConfigurationAndIdentityPriority()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(OpenSubtitlesMetadataPlugin).Assembly);
        Assert.NotNull(plugin);
        Assert.Equal("skycd.metadata-opensubtitles", plugin.Id);
        var source = Assert.IsType<OpenSubtitlesMetadataPlugin>(
            Assert.Single(plugin.Capabilities, capability => capability is IPluginConfigurationCapability));
        Assert.Single(source.Configurations);
        Assert.Equal(950, new OnlineMetadataProvider(plugin.Id, plugin.Version.ToString(), source).Priority);
    }

    [Fact]
    public void OpenSubtitles_RunsAfterMimeTypeDetection_WithRoomForOtherDetectors()
    {
        var mimeType = Priority(typeof(MimeTypeMetadataPlugin).Assembly);
        var openSubtitles = Priority(typeof(OpenSubtitlesMetadataPlugin).Assembly);

        Assert.Equal(1000, mimeType);
        Assert.Equal(950, openSubtitles);
        // 951-999 stays free for additional MIME detection/correction plugins that must run between them.
        Assert.True(mimeType - openSubtitles > 1);

        // The order comes from priority alone; neither plugin requires the other.
        Assert.Null(RequiredSource(typeof(MimeTypeMetadataPlugin).Assembly));
        Assert.Null(RequiredSource(typeof(OpenSubtitlesMetadataPlugin).Assembly));
    }

    private static int? Priority(Assembly assembly) =>
        int.TryParse(assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "SkyCD.Metadata.Priority")?.Value,
            out var value) ? value : null;

    private static string? RequiredSource(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "SkyCD.OnlineMetadata.Requires")?.Value;
}

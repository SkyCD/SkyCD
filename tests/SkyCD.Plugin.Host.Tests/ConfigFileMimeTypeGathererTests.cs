using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class ConfigFileMimeTypeGathererTests
{
    [Theory]
    [InlineData(".git/config", "text/x-git-config")]
    [InlineData(".ssh/config", "text/x-ssh-config")]
    [InlineData(".vscode/settings.json", "application/jsonc")]
    [InlineData("fstab", "text/x-fstab")]
    [InlineData("misc/config", null)]
    [InlineData("unknown.conf", null)]
    public async Task BuiltInStageRecognizesNamedConfigurationFiles(string path, string? expected)
    {
        var properties = new Dictionary<string, object?>();
        using var input = new MetadataGatheringInput { FileName = Path.GetFileName(path), Path = path };
        var manager = new MediaExtensionManager([]);
        manager.SetExtensionMimeTypeResolver(_ => null);

        await manager.ProcessBuiltInsAsync(MetadataTarget.Text(input.FileName!), input, properties);

        Assert.Equal(expected, properties.GetValueOrDefault(KnownPropertyKeys.MimeType));
    }

    [Fact]
    public async Task BuiltInStageRecognizesABareFileName()
    {
        var properties = new Dictionary<string, object?>();
        using var input = new MetadataGatheringInput { FileName = "fstab" };
        var manager = new MediaExtensionManager([]);

        await manager.ProcessBuiltInsAsync(MetadataTarget.Text("fstab"), input, properties);

        Assert.Equal("text/x-fstab", properties[KnownPropertyKeys.MimeType]);
    }
}

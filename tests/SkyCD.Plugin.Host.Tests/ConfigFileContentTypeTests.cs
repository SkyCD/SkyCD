using SkyCD.Plugin.Host.Media;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class ConfigFileContentTypeTests
{
    [Theory]
    [InlineData(".git/config", null, "text/x-git-config")]
    [InlineData("config", ".git", "text/x-git-config")]
    [InlineData("config", ".ssh", "text/x-ssh-config")]
    [InlineData(".vscode/settings.json", null, "application/jsonc")]
    [InlineData("fstab", null, "text/x-fstab")]
    [InlineData("config", "misc", null)]
    [InlineData("unknown.conf", null, null)]
    public void DetectRoutesOnlyRecognizedPaths(string name, string? parent, string? expected)
    {
        Assert.Equal(expected, ConfigFileContentType.Detect(name, parent));
    }
}

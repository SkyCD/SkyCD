using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Installation.Exceptions;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests.Installation;

public sealed class PluginPackageEntryNamesTests
{
    [Theory]
    [InlineData(@"lib\net10.0\plugin.dll", "lib/net10.0/plugin.dll")]
    [InlineData("lib/net10.0/plugin.dll", "lib/net10.0/plugin.dll")]
    [InlineData(@"lib\net10.0\plugin.dll/", "lib/net10.0/plugin.dll")]
    [InlineData("  lib/net10.0/plugin.dll  ", "lib/net10.0/plugin.dll")]
    [InlineData("./lib/net10.0/plugin.dll", "lib/net10.0/plugin.dll")]
    [InlineData("././lib/./plugin.dll", "lib/plugin.dll")]
    public void NormalizesPackageEntryNames(string raw, string expected)
    {
        Assert.Equal(expected, PluginPackageEntryNames.NormalizeOrNull(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../outside.txt")]
    [InlineData("lib/../../outside.txt")]
    [InlineData(@"lib\..\outside.txt")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\windows\system.dll")]
    [InlineData("C:/windows/system.dll")]
    [InlineData("lib/net10.0/evil\u0001.dll")]
    [InlineData("lib/net10.0/evil\u007F.dll")]
    public void RejectsEmptyOrUnsafeEntryNames(string? raw)
    {
        Assert.Null(PluginPackageEntryNames.NormalizeOrNull(raw));
    }

    [Fact]
    public void RejectsEntryAssemblyOutsideThePackageRoot()
    {
        using var workspace = new TestWorkspace();
        const string entryPath = "../outside.dll";

        var exception = Assert.Throws<PluginPackageAssemblyException>(() =>
            PluginAssemblyMetadataInspector.ReadEntryIdentity("Example.Plugin", workspace.Root, entryPath));

        Assert.Contains($"the entry assembly '{entryPath}' is missing", exception.Message);
    }
}

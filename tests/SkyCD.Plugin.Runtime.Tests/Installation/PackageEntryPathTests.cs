using System.IO;
using SkyCD.Core.Plugins.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests.Installation;

public sealed class PackageEntryPathTests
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
        var (success, normalized) = PackageEntryPath.TryNormalize(raw);
        Assert.True(success);
        Assert.Equal(expected, normalized);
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
        var (success, normalized) = PackageEntryPath.TryNormalize(raw);
        Assert.False(success);
        Assert.Empty(normalized);
    }

    [Fact]
    public void ResolvesInsideRootAndRejectsTraversalOutsideIt()
    {
        using var workspace = new TestWorkspace();
        var root = workspace.Root;

        var (success, inside) = PackageEntryPath.TryResolveUnderRoot(root, "lib/net10.0/plugin.dll");
        Assert.True(success);
        Assert.Equal(Path.Combine(root, "lib", "net10.0", "plugin.dll"), inside);

        Assert.False(PackageEntryPath.TryResolveUnderRoot(root, "../outside.txt").Success);
    }
}

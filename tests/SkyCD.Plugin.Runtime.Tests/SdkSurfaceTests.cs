using System;
using System.Linq;
using SkyCD.SDK.Plugins;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class SdkSurfaceTests
{
    [Fact]
    public void SdkAssemblyReferencesOnlyFrameworkAndApprovedSharedAssemblies()
    {
        var references = typeof(IPluginCapability).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => !name.StartsWith("System", StringComparison.Ordinal)
                && !name.Equals("netstandard", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("SkyCD.IO.FileSystem", StringComparison.Ordinal)
                && !name.Equals("GLib-2.0", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(references);
    }
    [Fact]
    public void SdkDoesNotExposeTemporaryFilesystemServiceContracts()
    {
        Assert.DoesNotContain(typeof(IPluginCapability).Assembly.GetExportedTypes(),
            type => type.Namespace == "SkyCD.SDK.FileSystem.Temporary");
    }
}

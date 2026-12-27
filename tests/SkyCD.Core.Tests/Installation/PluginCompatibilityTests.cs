using PluginCompatibilityEvaluator = SkyCD.Runtime.PluginMarketplace.Discovery.PluginCompatibilityEvaluator;
using NuGet.Versioning;
using System;
using System.IO;
using System.Reflection;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Installation;
using Xunit;

namespace SkyCD.Core.Tests;

/// <summary>Covers the single host-version check and the single attribute reader (issue #1228).</summary>
public sealed class PluginCompatibilityTests
{
    [Fact]
    public void Evaluator_AcceptsHostInsideStringBounds()
    {
        Assert.True(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(3, 5, 0), "3.0.0", "4.0.0", PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.False(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(2, 9, 9), "3.0.0", "4.0.0", PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.False(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(4, 0, 1), "3.0.0", "4.0.0", PluginRuntimeProfile.DefaultMinHostVersion));
    }

    [Fact]
    public void Evaluator_TreatsUnparsableBoundsAsAbsent()
    {
        Assert.True(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(3, 5, 0), "not-a-version", null, PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.True(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(9, 9, 9), null, "not-a-version", PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.True(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(3, 0, 0), null, null, PluginRuntimeProfile.DefaultMinHostVersion));
    }

    [Fact]
    public void Evaluator_FallsBackToDefaultMinWhenMinIsAbsent()
    {
        Assert.False(PluginCompatibilityEvaluator.IsCompatibleWithBounds(new NuGetVersion(2, 9, 9), null, null, PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.Equal(new NuGetVersion(3, 0, 0), PluginRuntimeProfile.DefaultMinHostVersion);
        Assert.Null(PluginCompatibilityEvaluator.TryParseBound("  "));
        Assert.Null(PluginCompatibilityEvaluator.TryParseBound("bogus"));
        Assert.Equal(new NuGetVersion(3, 0, 0), PluginCompatibilityEvaluator.TryParseBound(" 3.0.0 "));
    }

    [Fact]
    public void Snapshot_DelegatesToEvaluator()
    {
        var snapshot = new PluginAssemblyIdentitySnapshot
        {
            PluginId = "tests.snapshot",
            AssemblyName = "Tests.Snapshot",
            AssemblyVersion = "1.0.0",
            EntryAssemblyPath = "Tests.Snapshot.dll",
            MinHostVersion = "3.0.0",
            MaxHostVersion = "4.0.0"
        };

        Assert.True(snapshot.IsCompatibleWith(new NuGetVersion(3, 5, 0), PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.False(snapshot.IsCompatibleWith(new NuGetVersion(4, 0, 1), PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.Equal(new NuGetVersion(3, 0, 0), snapshot.GetEffectiveMinHostVersion(PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.Equal(new NuGetVersion(4, 0, 0), snapshot.EffectiveMaxHostVersion);
    }

    [Fact]
    public void Snapshot_FallsBackToDefaultMinForGarbage()
    {
        var snapshot = new PluginAssemblyIdentitySnapshot
        {
            PluginId = "tests.snapshot",
            AssemblyName = "Tests.Snapshot",
            AssemblyVersion = "1.0.0",
            EntryAssemblyPath = "Tests.Snapshot.dll",
            MinHostVersion = "bogus",
            MaxHostVersion = "bogus"
        };

        Assert.True(snapshot.IsCompatibleWith(new NuGetVersion(3, 5, 0), PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.Equal(new NuGetVersion(3, 0, 0), snapshot.GetEffectiveMinHostVersion(PluginRuntimeProfile.DefaultMinHostVersion));
        Assert.Null(snapshot.EffectiveMaxHostVersion);
    }

    [Fact]
    public void Reader_ReadsSliceIdentityWithoutLoading()
    {
        var attributes = PluginAssemblyAttributes.TryRead(SlicePath("Slice.dll"), PluginRuntimeProfile.Options);

        Assert.NotNull(attributes);
        Assert.Equal("SkyCD.Plugin.SlipSlice", attributes.AssemblyName);
        Assert.Equal(new Version(2, 5, 0, 0), attributes.AssemblyVersion);
        Assert.Equal("skycd.plugin.slip-slice", attributes.PluginId);
        Assert.Equal("3.0.0", attributes.MinHostVersion);
        Assert.Equal("4.0.0", attributes.MaxHostVersion);
    }

    [Fact]
    public void Reader_ReadsMissingMaxAsAbsent()
    {
        var attributes = PluginAssemblyAttributes.TryRead(SlicePath("ForeignSlice.dll"), PluginRuntimeProfile.Options);

        Assert.NotNull(attributes);
        Assert.Equal("skycd.plugin.foreign-slice", attributes.PluginId);
        Assert.Equal("3.0.0", attributes.MinHostVersion);
        Assert.Null(attributes.MaxHostVersion);
    }

    [Fact]
    public void Reader_ReturnsNullPluginIdForNonPluginAssembly()
    {
        var sdkPath = typeof(SkyCD.SDK.Attributes.PluginIdAttribute).Assembly.Location;
        var attributes = PluginAssemblyAttributes.TryRead(sdkPath, PluginRuntimeProfile.Options);

        Assert.NotNull(attributes);
        Assert.Null(attributes.PluginId);
    }

    private static string SlicePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, fileName);
}

using System;
using SkyCD.Plugin.Runtime.Hosting;
using PackageCompatibilityEvaluator = SkyCD.Runtime.PluginMarketplace.Discovery.PluginCompatibilityEvaluator;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>SkyCD host profile over the marketplace package's compatibility evaluator.</summary>
public static class PluginCompatibilityEvaluator
{
    public static readonly Version DefaultMinHostVersion = PluginRuntimeProfile.DefaultMinHostVersion;

    public static bool IsCompatible(Version minHostVersion, Version? maxHostVersion, Version hostVersion) =>
        PackageCompatibilityEvaluator.IsCompatible(minHostVersion, maxHostVersion, hostVersion);

    public static bool IsCompatibleWithBounds(Version? hostVersion, string? minHostVersion, string? maxHostVersion) =>
        PackageCompatibilityEvaluator.IsCompatibleWithBounds(hostVersion, minHostVersion, maxHostVersion,
            DefaultMinHostVersion);

    public static Version? TryParseBound(string? value) => PackageCompatibilityEvaluator.TryParseBound(value);
}

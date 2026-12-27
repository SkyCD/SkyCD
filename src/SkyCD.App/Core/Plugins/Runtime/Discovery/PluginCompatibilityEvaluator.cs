using NuGet.Versioning;
using System;
using SkyCD.Plugin.Runtime.Hosting;
using PackageCompatibilityEvaluator = SkyCD.Runtime.PluginMarketplace.Discovery.PluginCompatibilityEvaluator;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>SkyCD host profile over the marketplace package's compatibility evaluator.</summary>
public static class PluginCompatibilityEvaluator
{
    public static readonly NuGetVersion DefaultMinHostVersion = PluginRuntimeProfile.DefaultMinHostVersion;

    public static bool IsCompatible(NuGetVersion minHostVersion, NuGetVersion? maxHostVersion, NuGetVersion hostVersion) =>
        PackageCompatibilityEvaluator.IsCompatible(minHostVersion, maxHostVersion, hostVersion);

    public static bool IsCompatibleWithBounds(NuGetVersion? hostVersion, string? minHostVersion, string? maxHostVersion) =>
        PackageCompatibilityEvaluator.IsCompatibleWithBounds(hostVersion, minHostVersion, maxHostVersion,
            DefaultMinHostVersion);

    public static NuGetVersion? TryParseBound(string? value) => PackageCompatibilityEvaluator.TryParseBound(value);
}

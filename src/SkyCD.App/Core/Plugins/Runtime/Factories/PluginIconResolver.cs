using System.Collections.Generic;
using System.Reflection;
using SkyCD.Plugin.Runtime.Hosting;
using PackageIconResolver = SkyCD.Runtime.PluginMarketplace.Factories.PluginIconResolver;
using PackageIconFrame = SkyCD.Runtime.PluginMarketplace.Factories.PluginIconFrame;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves plugin artwork embedded under the SkyCD plugin resource name.</summary>
public static class PluginIconResolver
{
    internal const string EmbeddedIconResourceName = PluginRuntimeProfile.EmbeddedIconResourceName;

    public static byte[]? Resolve(Assembly assembly) =>
        PackageIconResolver.Resolve(assembly, EmbeddedIconResourceName);

    internal static IReadOnlyList<PackageIconFrame> ReadFrames(Assembly assembly) =>
        PackageIconResolver.ReadFrames(assembly, EmbeddedIconResourceName);
}

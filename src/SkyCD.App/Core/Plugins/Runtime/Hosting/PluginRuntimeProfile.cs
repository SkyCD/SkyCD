using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Runtime.PluginMarketplace;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Runtime.Marketplace;
using SkyCD.SDK.Attributes;

namespace SkyCD.Plugin.Runtime.Hosting;

/// <summary>SkyCD SDK and host assembly profile consumed by the plugin marketplace package.</summary>
public static class PluginRuntimeProfile
{
    /// <summary>Logical name of the ICO icon resource embedded in every plugin assembly.</summary>
    public const string EmbeddedIconResourceName = "SkyCD.Plugin.Icon.ico";

    public static readonly NuGetVersion DefaultMinHostVersion = new(3, 0, 0);

    private const string PluginIdAttributeFullName = "SkyCD.SDK.Attributes.PluginIdAttribute";
    private const string MinHostVersionAttributeFullName = "SkyCD.SDK.Attributes.MinHostVersionAttribute";
    private const string MaxHostVersionAttributeFullName = "SkyCD.SDK.Attributes.MaxHostVersionAttribute";
    private const string CapabilityInterfaceFullName = "SkyCD.SDK.Plugins.IPluginCapability";

    /// <summary>Assemblies always loaded from the host context instead of the plugin folder.</summary>
    public static readonly IReadOnlyCollection<string> SharedHostAssemblies = new HashSet<string>(
        StringComparer.OrdinalIgnoreCase)
    {
        "SkyCD.SDK",
        "Microsoft.Extensions.Logging.Abstractions",
        "SkyCD.Runtime.Environments",
        "SkyCD.UI",
        "SkyCD.UI.Components",
        "SkyCD.UI.Localization",
        "SkyCD.App",
        "SkyCD.Database.CouchbaseLite",
        "Couchbase.Lite",
        "CommandDotNet",
        "Avalonia",
        "Avalonia.Base",
        "Avalonia.Controls",
        "Avalonia.Markup",
        "Avalonia.Markup.Xaml",
        // Mapsui leases the host renderer through Avalonia.Skia's ISkiaSharpApiLeaseFeature. A second
        // copy would define a different feature type, so TryGetFeature returns null and the map stays blank.
        "Avalonia.Skia",
        "SkiaSharp",
        "HarfBuzzSharp",
        // Icon controls are styled by the host PackIconControl control theme in App.axaml.
        // Sharing them keeps plugin views on the host type and theme instead of the packaged
        // theme, which targets an older Avalonia binding API.
        "IconPacks.Avalonia",
        "IconPacks.Avalonia.Core",
        "IconPacks.Avalonia.Lucide",
        // The country flag artwork is drawn by SvgImage, whose Svg.Controls.Skia.Avalonia copy asks
        // the renderer for Avalonia.Skia's ISkiaSharpApiLeaseFeature. A private Avalonia.Skia would
        // make that feature lookup miss and draw nothing, so the whole SVG/Skia stack comes from the
        // host. Mapsui renders through the same shared Svg.Skia and SkiaSharp.
        "Flags.Icons",
        "Flags.Icons.Avalonia",
        "Svg.Controls.Skia.Avalonia",
        "Svg.Skia",
        "Svg.Custom",
        "Svg.Model",
        "Svg.Animation",
        "Svg.SceneGraph",
    };

    public static readonly PluginRuntimeOptions Options = new()
    {
        ContractInterfaceFullNames = [CapabilityInterfaceFullName],
        PluginIdAttributeFullName = PluginIdAttributeFullName,
        MinHostVersionAttributeFullName = MinHostVersionAttributeFullName,
        MaxHostVersionAttributeFullName = MaxHostVersionAttributeFullName,
        SharedHostAssemblies = SharedHostAssemblies,
        BuiltInPluginAssembly = typeof(PluginRuntimeProfile).Assembly,
        RequiredPluginAttributeFullName = typeof(RequiredPluginAttribute).FullName!,
        DefaultMinHostVersion = DefaultMinHostVersion,
        EntryTypePredicate = IsEntryType
    };

    public static SkyCD.Runtime.PluginMarketplace.PluginRuntime CreateRuntime(NuGetVersion hostVersion) =>
        new(hostVersion, Options, PluginRootResolver.CreatePluginInstallLayout(hostVersion),
            PluginCatalogDefaults.CreateOptions(hostVersion));

    private static bool IsEntryType(Type type) =>
        !type.IsAbstract &&
        (DiscoveredPluginFactory.IsBackgroundTaskType(type) ||
         (type.GetInterfaces().Any(static face =>
              string.Equals(face.FullName, CapabilityInterfaceFullName, StringComparison.Ordinal)) &&
          !type.GetInterfaces().Any(static face =>
              string.Equals(face.FullName, typeof(SkyCD.SDK.Plugins.IBackgroundTask).FullName,
                  StringComparison.Ordinal)))) &&
        DiscoveredPluginFactory.SupportsMetadataConstructor(type);
}

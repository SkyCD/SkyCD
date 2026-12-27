using System.Reflection;
using Microsoft.Extensions.Logging;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Transport;
using SkyCD.SDK.Plugins;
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
public sealed class PluginRuntimeProfile(
    NuGetVersion hostVersion,
    ILoggerFactory? loggerFactory = null,
    Func<IPluginCatalogCache>? createCatalogCache = null,
    Func<IPluginInstallLifecycle>? createInstallLifecycle = null) : IMarketplacePluginConfiguration
{
    private readonly PluginInstallLayout layout = PluginRootResolver.CreatePluginInstallLayout(hostVersion);
    private readonly PluginCatalogOptions catalog = PluginCatalogDefaults.CreateOptions(hostVersion);

    NuGetVersion IMarketplacePluginConfiguration.HostVersion => hostVersion;
    string IMarketplacePluginConfiguration.InstallRoot => layout.PluginRoot;
    string IMarketplacePluginConfiguration.StagingRoot => layout.StagingRoot;
    IReadOnlyList<Type> IMarketplacePluginConfiguration.ContractInterfaces => Options.ContractInterfaces;
    string IMarketplacePluginConfiguration.PluginIdAttributeFullName => Options.PluginIdAttributeFullName;
    string IMarketplacePluginConfiguration.MinHostVersionAttributeFullName => Options.MinHostVersionAttributeFullName;
    string IMarketplacePluginConfiguration.MaxHostVersionAttributeFullName => Options.MaxHostVersionAttributeFullName;
    string IMarketplacePluginConfiguration.RequiredPluginAttributeFullName => Options.RequiredPluginAttributeFullName;
    IReadOnlyCollection<string> IMarketplacePluginConfiguration.SharedHostAssemblies => Options.SharedHostAssemblies;
    Assembly? IMarketplacePluginConfiguration.BuiltInPluginAssembly => Options.BuiltInPluginAssembly;
    NuGetVersion IMarketplacePluginConfiguration.DefaultMinHostVersion => Options.DefaultMinHostVersion;
    bool? IMarketplacePluginConfiguration.IsEntryType(Type type) => IsEntryType(type);
    IReadOnlyList<Uri> IMarketplacePluginConfiguration.CatalogEndpoints => catalog.CatalogEndpoints;
    IReadOnlyList<Uri> IMarketplacePluginConfiguration.RetiredCatalogEndpoints => catalog.RetiredCatalogEndpoints;
    Uri? IMarketplacePluginConfiguration.ResolveFallbackArtwork(MarketplacePackage package) =>
        PluginCatalogDefaults.ResolveFallbackArtwork(package);
    ILoggerFactory? IMarketplacePluginConfiguration.LoggerFactory => loggerFactory;

    IPluginCatalogCache IMarketplacePluginConfiguration.CreateCatalogCache() =>
        createCatalogCache?.Invoke() ?? new InMemoryPluginCatalogCache();

    IPluginInstallLifecycle? IMarketplacePluginConfiguration.CreateInstallLifecycle() =>
        createInstallLifecycle?.Invoke();

    /// <summary>Logical name of the ICO icon resource embedded in every plugin assembly.</summary>
    public const string EmbeddedIconResourceName = "SkyCD.Plugin.Icon.ico";

    public static readonly NuGetVersion DefaultMinHostVersion = new(3, 0, 0);

    private const string PluginIdAttributeFullName = "SkyCD.SDK.Attributes.PluginIdAttribute";
    private const string MinHostVersionAttributeFullName = "SkyCD.SDK.Attributes.MinHostVersionAttribute";
    private const string MaxHostVersionAttributeFullName = "SkyCD.SDK.Attributes.MaxHostVersionAttribute";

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
        ContractInterfaces = [typeof(IPluginCapability)],
        PluginIdAttributeFullName = PluginIdAttributeFullName,
        MinHostVersionAttributeFullName = MinHostVersionAttributeFullName,
        MaxHostVersionAttributeFullName = MaxHostVersionAttributeFullName,
        SharedHostAssemblies = SharedHostAssemblies,
        BuiltInPluginAssembly = typeof(PluginRuntimeProfile).Assembly,
        RequiredPluginAttributeFullName = typeof(RequiredPluginAttribute).FullName!,
        DefaultMinHostVersion = DefaultMinHostVersion,
        EntryTypePredicate = IsEntryType
    };

    private static bool IsEntryType(Type type) =>
        !type.IsAbstract &&
        (DiscoveredPluginFactory.IsBackgroundTaskType(type) ||
         (Options.MatchesMetadataContract(type) &&
          !type.GetInterfaces().Any(static face =>
              string.Equals(face.FullName, typeof(SkyCD.SDK.Plugins.IBackgroundTask).FullName,
                  StringComparison.Ordinal)))) &&
        DiscoveredPluginFactory.SupportsMetadataConstructor(type);
}

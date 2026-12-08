using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace SkyCD.Plugin.Runtime.Loading;

/// <summary>
/// One collectible load context per installed plugin folder (issue #1229). The plugin's entry
/// assembly and its private dependencies resolve inside the folder through an
/// <see cref="AssemblyDependencyResolver"/>; shared host assemblies always come from the default
/// context so SDK types, Avalonia controls and UI localization state are shared. Anything the folder does not carry
/// falls back to the default context (framework and already-loaded host assemblies).
/// </summary>
/// <remarks>
/// Superseded contexts remain usable while any caller retains their assemblies or capabilities.
/// They are collectible once the host releases those references.
/// </remarks>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    // The CLR can finalize a collectible context while its entry assembly is still in use.
    // Keep the resolver alive for that assembly's lifetime so lazy dependency loads still work.
    private static readonly ConditionalWeakTable<Assembly, PluginLoadContext> EntryContexts = new();
    private static readonly HashSet<string> SharedHostAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "SkyCD.SDK",
        "SkyCD.UI",
        "SkyCD.Presentation",
        // The catalog provider exposes Documents types backed by these repository assemblies.
        "SkyCD.Documents",
        "SkyCD.Couchbase",
        "Couchbase.Lite",
        "SkyCD.Plugin.Feature.Translation.Contracts",
        "SkyCD.Plugin.Filter.AiContent.Contracts",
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
        "Avalonia.Skia",
        "Flags.Icons",
        "Flags.Icons.Avalonia",
        "Svg.Controls.Skia.Avalonia",
        "Svg.Skia",
        "Svg.Custom",
        "Svg.Model",
        "Svg.Animation",
        "Svg.SceneGraph",
        "SkiaSharp",
        "HarfBuzzSharp",
    };

    private static readonly HashSet<string> InstalledProviderAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "SkyCD.Plugin.Feature.Translation",
        "SkyCD.Plugin.Metadata.Xmp",
    };

    internal static bool IsInstalledProviderAssembly(string? name) =>
        name is not null && InstalledProviderAssemblies.Contains(name);

    private readonly Func<string, Assembly?>? resolveInstalledProvider;
    private AssemblyDependencyResolver? resolver;

    public string PluginDirectory { get; }

    public PluginLoadContext(string pluginDirectory) : this(pluginDirectory, null)
    {
    }

    internal PluginLoadContext(string pluginDirectory, Func<string, Assembly?>? resolveInstalledProvider)
        : base($"SkyCD plugin: {pluginDirectory}", isCollectible: true)
    {
        if (string.IsNullOrWhiteSpace(pluginDirectory))
        {
            throw new ArgumentException("Plugin directory must not be empty.", nameof(pluginDirectory));
        }

        PluginDirectory = Path.GetFullPath(pluginDirectory);
        this.resolveInstalledProvider = resolveInstalledProvider;
    }

    public static bool IsSharedHostAssembly(string? assemblyName) =>
        !string.IsNullOrWhiteSpace(assemblyName) && SharedHostAssemblies.Contains(assemblyName!);

    /// <summary>Loads the entry assembly of this plugin folder into this context.</summary>
    public Assembly LoadEntry(string entryAssemblyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryAssemblyPath);
        var fullPath = Path.GetFullPath(entryAssemblyPath);
        // The resolver reads the entry's .deps.json. A directory path never matches one.
        resolver ??= new AssemblyDependencyResolver(fullPath);
        var entry = LoadFromAssemblyPath(fullPath);
        EntryContexts.GetValue(entry, _ => this);
        return entry;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is { } name && SharedHostAssemblies.Contains(name))
        {
            return null;
        }

        if (assemblyName.Name is { } providerName && IsInstalledProviderAssembly(providerName))
        {
            var provider = resolveInstalledProvider?.Invoke(providerName);
            return provider?.GetName().Version >= assemblyName.Version ? provider : null;
        }

        var path = resolver?.ResolveAssemblyToPath(assemblyName);
        if (path is not null)
        {
            return LoadFromAssemblyPath(path);
        }

        return null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedAssemblyName)
    {
        var path = resolver?.ResolveUnmanagedDllToPath(unmanagedAssemblyName);
        if (path is not null)
        {
            return LoadUnmanagedDllFromPath(path);
        }

        return base.LoadUnmanagedDll(unmanagedAssemblyName);
    }
}

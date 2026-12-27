using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Runtime.PluginMarketplace.Factories;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Runtime wrapper for a loaded plugin and discovered capabilities.
/// </summary>
public sealed class DiscoveredPlugin
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public PluginAuthorDocument? Author { get; init; }

    public string? ProjectUrl { get; init; }

    public required Version Version { get; init; }

    public required NuGetVersion MinHostVersion { get; init; }

    public NuGetVersion? MaxHostVersion { get; init; }

    public string Description { get; init; } = string.Empty;

    /// <summary>Primary format extension without a leading dot, shown with the plugin details.</summary>
    public string? PrimaryExtension { get; init; }

    /// <summary>
    /// PNG frame extracted from the plugin's ICO, or <see langword="null"/> when the plugin ships none.
    /// </summary>
    public byte[]? Icon { get; init; }

    /// <summary>
    /// Every square PNG frame from the plugin's ICO; transient display data, never persisted.
    /// </summary>
    public IReadOnlyList<PluginIconFrame> IconFrames { get; init; } = [];

    /// <summary>
    /// Returns the frame closest to the requested render size, falling back to the persisted
    /// largest frame when the icon set is unavailable.
    /// </summary>
    public byte[]? GetIconNearest(int targetSize) =>
        PluginIconFrame.SelectNearest(IconFrames, targetSize) ?? Icon;

    public required string FileName { get; init; }

    /// <summary>Full path of the discovered assembly, or empty when the host loaded it without a file location.</summary>
    public string AssemblyLocation { get; init; } = string.Empty;

    public required IReadOnlyCollection<IPluginCapability> Capabilities { get; init; }

    public IReadOnlyCollection<IBackgroundTask> BackgroundTasks { get; init; } = [];

    /// <summary>Service instances exported by this plugin for lookup by name.</summary>
    public IReadOnlyDictionary<string, object> NamedServices { get; init; } =
        new Dictionary<string, object>(StringComparer.Ordinal);

    public IReadOnlyList<EmbeddedTranslationCatalog> TranslationCatalogs { get; init; } = [];

    public IReadOnlyList<string> RequiredPluginIds { get; init; } = [];

    /// <summary>
    /// Plugin ids this plugin replaces. The host hides a replaced plugin once every source it provides
    /// is served by an installed replacement, so an upgrade does not keep duplicate providers active.
    /// </summary>
    public IReadOnlyList<string> ReplacedPluginIds { get; init; } = [];

    internal DependencyPluginServiceContainer? DependencyServices { get; init; }

    public PluginDocument ToDocument()
    {
        return new PluginDocument
        {
            Id = Id,
            Name = Name,
            Author = Author,
            ProjectUrl = ProjectUrl,
            Version = Version.ToString(),
            Constraints = new PluginConstraintsDocument
            {
                MinHostVersion = MinHostVersion.ToString(),
                MaxHostVersion = MaxHostVersion?.ToString()
            },
            Description = Description,
            PrimaryExtension = PrimaryExtension,
            IconPng = Icon is { Length: > 0 } ? Convert.ToBase64String(Icon) : null,
            AssemblyPath = FileName,
            InstallFolder = string.IsNullOrWhiteSpace(AssemblyLocation)
                ? string.Empty
                : Path.GetDirectoryName(AssemblyLocation) ?? string.Empty,
            IsEnabled = RequiredPluginIds.Count == 0,
            IsAvailable = true,
            LastDiscoveredAt = DateTimeOffset.UtcNow
        };
    }
}

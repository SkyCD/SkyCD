using System;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Plugin.Runtime.Repositories;

namespace SkyCD.Plugin.Runtime.Documents;

[CouchbaseDocument("plugins", typeof(PluginRepository))]
public sealed class PluginDocument
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public PluginAuthorDocument? Author { get; set; }

    public string? ProjectUrl { get; set; }

    public string Version { get; set; } = "1.0.0";

    public PluginConstraintsDocument Constraints { get; set; } = new();

    public string Description { get; set; } = string.Empty;

    public string? PrimaryExtension { get; set; }

    /// <summary>Base64 PNG frame last extracted from the plugin's ICO, so stale descriptors keep their icon.</summary>
    public string? IconPng { get; set; }

    public string AssemblyPath { get; set; } = string.Empty;

    /// <summary>Folder that held the plugin assembly when it was last discovered; kept for stale descriptors.</summary>
    public string InstallFolder { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    /// <summary>Whether the enabled state was explicitly saved, even before discovery.</summary>
    public bool IsEnabledExplicitlySet { get; set; }

    public bool IsAvailable { get; set; } = true;

    public bool IsHostIncompatible { get; set; }

    public DateTimeOffset LastDiscoveredAt { get; set; }
}

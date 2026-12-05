using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Represents a plugin item in the Options dialog.
/// </summary>
public sealed partial class OptionsPluginItem : ObservableObject
{
    public OptionsPluginItem(
        string name,
        string type,
        string extendedInfo,
        bool isEnabled = true,
        string? id = null,
        string? authorUrl = null,
        string? description = null,
        string? primaryExtension = null,
        string? projectUrl = null,
        string? version = null,
        string? capabilityType = null,
        long? sizeBytes = null,
        PluginUpdateSource? updateSource = null,
        byte[]? icon = null,
        byte[]? listIcon = null,
        bool canBeUninstalled = false,
        string? pluginFolder = null)
    {
        Name = name;
        Type = type;
        AuthorUrl = authorUrl;
        ExtendedInfo = extendedInfo;
        this.isEnabled = isEnabled;
        Id = string.IsNullOrWhiteSpace(id) ? name : id;
        Description = description ?? string.Empty;
        PrimaryExtension = string.IsNullOrWhiteSpace(primaryExtension) ? null : primaryExtension;
        ProjectUrl = string.IsNullOrWhiteSpace(projectUrl) ? null : projectUrl;
        Version = string.IsNullOrWhiteSpace(version) ? null : version;
        CapabilityType = string.IsNullOrWhiteSpace(capabilityType) ? null : capabilityType;
        SizeBytes = sizeBytes;
        UpdateSource = updateSource;
        Icon = icon is { Length: > 0 } ? icon : null;
        ListIcon = listIcon is { Length: > 0 } ? listIcon : Icon;
        CanBeUninstalled = canBeUninstalled;
        PluginFolder = string.IsNullOrWhiteSpace(pluginFolder) ? null : pluginFolder;
    }

    public string Id { get; }
    public bool IsAvailable { get; init; } = true;
    public bool IsHostIncompatible { get; init; }
    public string AvailabilityLabel => IsAvailable ? string.Empty : LocalizationService.Current.Get(
        IsHostIncompatible ? TextKeys.PluginIncompatible : TextKeys.PluginUnavailable);
    public IReadOnlyList<string> RequiredPluginIds { get; init; } = [];

    /// <summary>Provider contracts this plugin requests from another plugin.</summary>
    public IReadOnlyList<PluginCapabilityRequirement> RequiredCapabilities { get; init; } = [];

    /// <summary>Contract identities this plugin publishes for other plugins.</summary>
    public IReadOnlyList<string> ProvidedCapabilityTypes { get; init; } = [];

    /// <summary>Stable identity of a capability contract; matches across collectible plugin contexts.</summary>
    public static string GetCapabilityTypeId(Type capabilityType) =>
        capabilityType.AssemblyQualifiedName ?? capabilityType.FullName ?? capabilityType.Name;

    /// <summary>
    /// True when the catalog installer owns the plugin files and can delete them. Manual, bundled and
    /// otherwise externally managed plugins stay removable only outside SkyCD.
    /// </summary>
    public bool CanBeUninstalled { get; }

    /// <summary>Folder that held the plugin assembly when it was last seen; <c>null</c> when unknown.</summary>
    public string? PluginFolder { get; }

    public bool HasPluginFolder => !string.IsNullOrWhiteSpace(PluginFolder);

    public string Name { get; }

    /// <summary>Author/vendor name, with the caller's unknown-author fallback already applied.</summary>
    public string Type { get; }

    public string? AuthorUrl { get; }

    /// <summary>Project homepage declared by the plugin manifest.</summary>
    public string? ProjectUrl { get; }

    /// <summary>Plugin version, when the host could resolve it.</summary>
    public string? Version { get; }

    /// <summary>Implemented capability types, when the plugin assembly could be inspected.</summary>
    public string? CapabilityType { get; }

    /// <summary>On-disk size of the plugin folder; <c>null</c> when no file location is known.</summary>
    public long? SizeBytes { get; }

    /// <summary>Update channel when the install state is known; <c>null</c> for stale descriptors.</summary>
    public PluginUpdateSource? UpdateSource { get; }

    /// <summary>Primary format extension without a leading dot, when the plugin declares one.</summary>
    public string? PrimaryExtension { get; }

    /// <summary>PNG frame extracted from the plugin's ICO, or <see langword="null"/> when it ships none.</summary>
    public byte[]? Icon { get; }

    /// <summary>
    /// PNG frame sized for the installed list rows; the details header uses <see cref="Icon"/>.
    /// Falls back to <see cref="Icon"/> when no row-sized frame is available.
    /// </summary>
    public byte[]? ListIcon { get; }

    /// <summary>True when the plugin ships an icon; otherwise the page renders the neutral glyph.</summary>
    public bool HasBitmapIcon => Icon is { Length: > 0 };

    /// <summary>True when the list row can show a bitmap; otherwise the row renders the neutral glyph.</summary>
    public bool HasListBitmapIcon => ListIcon is { Length: > 0 };

    public string ExtendedInfo { get; }

    public string Description { get; }

    [ObservableProperty] private bool isEnabled;
}

/// <summary>One capability contract a plugin requests, with a display name for options messages.</summary>
public sealed record PluginCapabilityRequirement(string Id, string DisplayName);

/// <summary>A missing plugin or capability provider that blocks enabling a plugin.</summary>
internal sealed record MissingPluginDependency(string Name, bool IsCapability);

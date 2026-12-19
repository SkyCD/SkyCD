using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.PluginMarketplace.Installation;

namespace SkyCD.Presentation.Plugins;

/// <summary>Result of removing a plugin that has no catalog installation receipt.</summary>
public enum ExternalPluginRemovalStatus
{
    /// <summary>The plugin folder and its registration were removed.</summary>
    Removed,

    /// <summary>The registration was removed; the plugin files were already gone.</summary>
    FilesAlreadyGone,

    /// <summary>The plugin's entry assembly and registration were removed; other files remain in its folder.</summary>
    FilesLeftBehind,

    /// <summary>Nothing was removed because the files belong to another plugin or to the catalog.</summary>
    FilesKept,

    /// <summary>Nothing was removed because the plugin's files matched more than one folder.</summary>
    FilesUnlocated,

    /// <summary>Nothing was removed because the files could not be deleted.</summary>
    Failed
}

/// <summary>Outcome of removing a plugin that was installed outside the catalog.</summary>
public sealed record ExternalPluginRemovalResult(
    ExternalPluginRemovalStatus Status,
    string? Folder = null,
    PluginInstallFailureReason FailureReason = PluginInstallFailureReason.None);

/// <summary>
/// Removes a plugin that the catalog installer does not own, so externally installed plugins can be uninstalled
/// from Options without deleting files that belong to other plugins.
/// </summary>
public interface IExternalPluginRemovalService
{
    Task<ExternalPluginRemovalResult> RemoveAsync(string pluginId, CancellationToken cancellationToken = default);
}

using Microsoft.Extensions.Logging;
using SkyCD.Runtime.PluginMarketplace;

namespace SkyCD.Plugin.Runtime.Hosting;

/// <summary>SkyCD's logging policy for structured marketplace notifications.</summary>
internal static class PluginMarketplaceLogging
{
    internal static void Attach(PluginMarketplaceInstance marketplace, ILogger logger)
    {
        marketplace.DiscoveryRootMissing += (_, data) =>
            logger.LogWarning("Plugin directory not found: {Directory}", data.DirectoryPath);
        marketplace.DiscoveryRootScanFailed += (_, data) =>
            logger.LogWarning(data.Exception, "Could not scan plugin directory {Directory}", data.DirectoryPath);
        marketplace.PluginAssemblySkipped += (_, data) =>
            logger.LogWarning(data.Exception, "Skipped plugin assembly {AssemblyPath} with reason {Reason}",
                data.AssemblyPath, data.Reason);
        marketplace.PluginDependencyInspectionFailed += (_, data) =>
            logger.LogWarning(data.Exception, "Could not inspect plugin assembly dependencies for {AssemblyName}",
                data.AssemblyName);
        marketplace.InstallDestinationUnavailable += (_, data) =>
            logger.LogWarning(data.Exception, "Could not use plugin destination {InstallRoot} for {PackageId}",
                data.InstallRoot, data.PackageId);
        marketplace.PackageStaged += (_, data) =>
            logger.LogInformation("Staged plugin {PluginId} version {Version}", data.PluginId, data.Version);
        marketplace.PackageRejected += (_, data) =>
            logger.LogWarning(data.Exception, "Rejected plugin package {PackageId} {Version} with reason {Reason}",
                data.PackageId, data.Version, data.Reason);
        marketplace.PendingOperationCancelled += (_, data) =>
            logger.LogInformation("Discarded pending operation for plugin {PluginId} version {Version}",
                data.PluginId, data.Version);
        marketplace.UnsafeUninstallPath += (_, data) =>
            logger.LogWarning("Refused to uninstall plugin {PluginId} from {Folder}", data.PluginId, data.Folder);
        marketplace.UninstallDeferred += (_, data) =>
            logger.LogInformation("Deferred uninstall of plugin {PluginId} in {Folder}", data.PluginId, data.Folder);
        marketplace.ExternalPluginRemoved += (_, data) =>
            logger.LogInformation("Removed manually installed plugin {PluginId} from {Folder}", data.PluginId,
                data.Folder);
        marketplace.RuntimeReleaseFailed += (_, data) =>
            logger.LogWarning(data.Exception, "Could not release runtimes for plugin {PluginId}", data.PluginId);
        marketplace.PluginUninstalled += (_, data) =>
            logger.LogInformation("Uninstalled plugin {PluginId} version {Version}", data.PluginId, data.Version);
        marketplace.UninstallRestoreFailed += (_, data) =>
            logger.LogCritical(data.Exception, "Could not restore plugin {PluginId} from {UninstallFolder} to {InstallFolder}",
                data.PluginId, data.UninstallFolder, data.InstallFolder);
        marketplace.UninstallCleanupFailed += (_, data) =>
            logger.LogWarning(data.Exception, "Could not clean up after uninstalling plugin {PluginId}", data.PluginId);
        marketplace.PluginActivationFailed += (_, data) =>
            logger.LogError(data.Exception,
                "Activation of plugin {PluginId} version {Version} failed with {Reason}. Previous version: {PreviousVersion}. Rollback attempted: {RollbackAttempted}",
                data.PluginId, data.Version, data.Reason, data.PreviousVersion, data.RollbackAttempted);
        marketplace.PluginActivated += (_, data) =>
            logger.LogInformation("Activated plugin {PluginId} version {Version}", data.PluginId, data.Version);
        marketplace.PluginRollbackFailed += (_, data) =>
            logger.LogCritical(data.Exception, "Could not restore plugin {PluginId} in {InstallFolder} from {BackupPath}",
                data.PluginId, data.InstallFolder, data.BackupPath);
        marketplace.StagingStorageUnavailable += (_, data) =>
            logger.LogWarning(data.Exception, "Could not stage plugin {PluginId} in {StagingRoot}", data.PluginId,
                data.StagingRoot);
    }
}

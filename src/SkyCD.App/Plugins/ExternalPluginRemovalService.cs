using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Plugins;

namespace SkyCD.App.Plugins;

/// <summary>Host state the external removal service needs, kept behind a seam so the decision logic is testable.</summary>
internal interface IExternalPluginRemovalContext
{
    IReadOnlyList<PluginDocument> GetPluginDescriptors();

    IReadOnlyList<(string PluginId, string AssemblyLocation)> GetDiscoveredPluginLocations();

    IReadOnlyList<string> GetPluginRoots();

    Task<PluginInstallResult> UninstallExternalFolderAsync(string pluginId, string folder,
        CancellationToken cancellationToken);

    bool RemovePluginRegistration(string pluginId);
}

internal sealed class ExternalPluginRemovalContext(
    PluginManager pluginManager,
    ConfiguredPluginInstaller installer) : IExternalPluginRemovalContext
{
    public IReadOnlyList<PluginDocument> GetPluginDescriptors() => pluginManager.GetPluginDescriptors();

    public IReadOnlyList<(string PluginId, string AssemblyLocation)> GetDiscoveredPluginLocations() =>
        pluginManager.AvailablePlugins
            .Where(static plugin => !string.IsNullOrWhiteSpace(plugin.AssemblyLocation))
            .Select(static plugin => (plugin.Id, plugin.AssemblyLocation))
            .ToArray();

    public IReadOnlyList<string> GetPluginRoots() => installer.GetPluginRoots();

    public Task<PluginInstallResult> UninstallExternalFolderAsync(string pluginId, string folder,
        CancellationToken cancellationToken) =>
        installer.UninstallExternalFolderAsync(pluginId, folder, cancellationToken);

    public bool RemovePluginRegistration(string pluginId) => pluginManager.RemovePluginDescriptor(pluginId);
}

/// <summary>
/// Removes plugins that have no catalog installation receipt. The plan deletes only a dedicated folder below a
/// plugin root; shared, nested, ambiguous or already missing files leave the files alone and drop the stale
/// registration instead, so the plugin stops occupying the Options list.
/// </summary>
internal sealed class ExternalPluginRemovalService(
    IExternalPluginRemovalContext context,
    ILogger<ExternalPluginRemovalService> logger) : IExternalPluginRemovalService
{
    public async Task<ExternalPluginRemovalResult> RemoveAsync(string pluginId,
        CancellationToken cancellationToken = default)
    {
        var descriptors = context.GetPluginDescriptors();
        var target = descriptors.FirstOrDefault(descriptor =>
            string.Equals(descriptor.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesAlreadyGone);
        }

        var otherFileNames = descriptors
            .Where(descriptor => !string.Equals(descriptor.Id, pluginId, StringComparison.OrdinalIgnoreCase))
            .Select(static descriptor => Path.GetFileName(descriptor.AssemblyPath))
            .Where(static fileName => !string.IsNullOrWhiteSpace(fileName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var otherLocations = context.GetDiscoveredPluginLocations()
            .Where(location => !string.Equals(location.PluginId, pluginId, StringComparison.OrdinalIgnoreCase))
            .Select(static location => location.AssemblyLocation)
            .ToArray();

        var plan = ExternalPluginRemovalPlanner.Plan(pluginId, target.AssemblyPath, target.InstallFolder,
            context.GetPluginRoots(), otherFileNames, otherLocations);

        return plan.Kind switch
        {
            ExternalPluginRemovalPlanKind.DeleteFolder => await DeleteFolderAsync(pluginId, plan, cancellationToken)
                .ConfigureAwait(false),
            ExternalPluginRemovalPlanKind.DeleteAssembly => DeleteAssembly(pluginId, plan, target.AssemblyPath),
            ExternalPluginRemovalPlanKind.RemoveRegistration => RemoveRegistration(pluginId),
            _ => KeepFiles(plan)
        };
    }

    private async Task<ExternalPluginRemovalResult> DeleteFolderAsync(string pluginId,
        ExternalPluginRemovalPlan plan, CancellationToken cancellationToken)
    {
        var result = await context.UninstallExternalFolderAsync(pluginId, plan.Folder!, cancellationToken)
            .ConfigureAwait(false);
        if (result.IsSuccess)
        {
            context.RemovePluginRegistration(pluginId);
            logger.LogInformation("Removed externally installed plugin {PluginId} from {Folder}.", pluginId,
                plan.Folder);
            return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.Removed, plan.Folder);
        }

        if (result.FailureReason == PluginInstallFailureReason.NotCatalogOwned)
        {
            // The folder gained a receipt between planning and deletion; its files belong to the catalog.
            return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesKept, plan.Folder);
        }

        logger.LogWarning("Could not remove external plugin {PluginId} from {Folder}: {Reason}.", pluginId,
            plan.Folder, result.FailureReason);
        return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.Failed, plan.Folder,
            result.FailureReason);
    }

    // Deleting the entry assembly stops discovery from loading the plugin, so the registration removal
    // survives the next scan while other files in a shared folder stay untouched.
    private ExternalPluginRemovalResult DeleteAssembly(string pluginId, ExternalPluginRemovalPlan plan,
        string entryAssemblyPath)
    {
        try
        {
            File.Delete(entryAssemblyPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception,
                "Could not delete the assembly of external plugin {PluginId} at {Path}.", pluginId,
                entryAssemblyPath);
            return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.Failed, plan.Folder,
                PluginInstallFailureReason.DestinationUnavailable);
        }

        context.RemovePluginRegistration(pluginId);
        logger.LogInformation("Deleted the assembly of external plugin {PluginId} at {Path}.", pluginId,
            entryAssemblyPath);
        return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesLeftBehind, plan.Folder);
    }

    private ExternalPluginRemovalResult RemoveRegistration(string pluginId)
    {
        context.RemovePluginRegistration(pluginId);
        return new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesAlreadyGone);
    }

    private static ExternalPluginRemovalResult KeepFiles(ExternalPluginRemovalPlan plan) => plan.Reason
        == ExternalPluginRemovalPlanReason.MultipleLocations
        ? new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesUnlocated, plan.Folder)
        : new ExternalPluginRemovalResult(ExternalPluginRemovalStatus.FilesKept, plan.Folder);
}

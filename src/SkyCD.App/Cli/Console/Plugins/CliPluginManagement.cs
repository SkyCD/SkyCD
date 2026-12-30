using System;
using CommandDotNet;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Cli.Extensions;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;

namespace SkyCD.Cli.Console.Plugins;

internal sealed class CliPluginManagement(
    Func<bool, CancellationToken, Task<PluginCatalogSnapshot>> loadCatalog,
    IPluginPackageInstaller installer,
    IPluginInstallStateSource states,
    IPluginPackageUninstaller uninstaller,
    PluginManager pluginManager,
    CliCommandExecutionContext context,
    IConsole console)
{
    public async Task<CliExitCodes> UpdateAsync()
    {
        var catalog = await ReadCatalogAsync(refresh: true);
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        var packageCount = catalog.Packages.Count;
        if (context.JsonOutput)
        {
            await console.Out.WriteJsonAsync(new { command = "plugins update", packageCount }, context.Host.JsonOptions);
        }
        else
        {
            await console.Out.WriteLineAsync(CliText.Format("message.cli_marketplace.index_refreshed", packageCount));
        }

        return CliExitCodes.Success;
    }

    public async Task<CliExitCodes> SearchAsync(string? query)
    {
        var catalog = await ReadCatalogAsync();
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        var packages = catalog.Packages
            .Where(package => string.IsNullOrWhiteSpace(query) ||
                              package.PackageId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                              package.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(package => package.PackageId, StringComparer.OrdinalIgnoreCase)
            .Select(package => new
            {
                package.PackageId,
                Title = package.Title,
                Version = package.BestRelease?.Version.Normalized,
                Source = package.SourceUri
            }).ToArray();

        if (context.JsonOutput)
        {
            await console.Out.WriteJsonAsync(new { packages }, context.Host.JsonOptions);
        }
        else if (packages.Length == 0)
        {
            await console.Out.WriteLineAsync(CliText.Get("message.cli_marketplace.empty_search"));
        }
        else
        {
            foreach (var package in packages)
            {
                await console.Out.WriteLineAsync($"{package.PackageId} ({package.Title}) {package.Version ?? CliText.Get("message.cli_marketplace.no_release")}");
            }
        }

        return CliExitCodes.Success;
    }

    public async Task<CliExitCodes> InstallAsync(string packageId)
    {
        var existing = states.GetInstallStates().Values.FirstOrDefault(state =>
            string.Equals(state.PackageId, packageId, StringComparison.OrdinalIgnoreCase) &&
            (state.ActiveVersion is not null || state.RestartRequired));
        if (existing is not null)
        {
            if (existing.IsUninstallPending)
            {
                return await FailAsync(CliText.Format("message.cli_marketplace.pending_reinstall", existing.PluginId));
            }

            return await WriteResultAsync("install",
                new Change(existing.PluginId, existing.PendingVersion ?? existing.ActiveVersion, existing.RestartRequired,
                    existing.RestartRequired ? new ChangeMessage("Already scheduled for", "message.cli_marketplace.change.already_scheduled_for") : new ChangeMessage("Already installed", "message.cli_marketplace.change.already_installed")));
        }

        var catalog = await ReadCatalogAsync();
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        if (catalog.FindBestRelease(packageId) is not { } release)
        {
            return await FailAsync(CliText.Format("message.cli_marketplace.no_compatible_release", packageId));
        }

        return await WriteInstallResultAsync("install", await StageAsync(release),
            new ChangeMessage("Installed", "message.cli_marketplace.change.installed"), new ChangeMessage("Installation scheduled", "message.cli_marketplace.change.installation_scheduled"));
    }

    public async Task<CliExitCodes> UninstallAsync(string pluginId)
    {
        var matches = FindInstallations(pluginId).ToArray();
        if (matches.Length != 1)
        {
            return await ReportInstallationMatchAsync(pluginId, matches.Length);
        }

        var state = matches[0];
        var result = state.IsFreshInstall && state.RestartRequired && !state.IsUninstallPending
            ? await installer.CancelPendingAsync(state.PluginId, context.CancellationToken)
            : await uninstaller.UninstallAsync(state.PluginId, context.CancellationToken);
        return await WriteInstallResultAsync("uninstall", result, new ChangeMessage("Uninstalled", "message.cli_marketplace.change.uninstalled"), new ChangeMessage("Uninstall scheduled", "message.cli_marketplace.change.uninstall_scheduled"));
    }

    public async Task<CliExitCodes> UpgradeAsync(string? pluginId)
    {
        var installations = FindInstallations(pluginId).Where(state => state.ActiveVersion is not null).ToArray();
        if (pluginId is not null && installations.Length != 1)
        {
            return await ReportInstallationMatchAsync(pluginId, installations.Length);
        }

        if (installations.Length == 0)
        {
            return await WriteResultsAsync("upgrade", [], CliText.Get("message.cli_marketplace.empty_installations"));
        }

        var catalog = await ReadCatalogAsync();
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        var changes = new List<Change>();
        var exitCode = CliExitCodes.Success;
        foreach (var state in installations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (state.IsUninstallPending)
            {
                if (pluginId is not null)
                {
                    return await FailAsync(CliText.Format("message.cli_marketplace.pending_uninstall", state.PluginId));
                }

                continue;
            }

            // Keep updates on the original feed recorded in the install receipt.
            var release = catalog.FindPackages(state.PackageId ?? state.PluginId)
                .Select(package => package.BestRelease)
                .OfType<MarketplaceRelease>()
                .Where(candidate => Uri.TryCreate(state.SourceUrl, UriKind.Absolute, out var feed) &&
                                    candidate.FeedUri.Equals(feed))
                .MaxBy(candidate => candidate.Version);
            var currentVersion = state.RestartRequired ? state.PendingVersion : state.ActiveVersion;
            if (release is null || !PluginPackageVersion.TryParse(currentVersion, out var version))
            {
                await console.Error.WriteLineAsync(CliText.Format("message.cli_marketplace.no_compatible_upgrade", state.PluginId));
                exitCode = CliExitCodes.CommandFailed;
                continue;
            }

            if (release.Version.CompareTo(version) <= 0)
            {
                continue;
            }

            var result = await StageAsync(release);
            if (!result.IsSuccess)
            {
                await console.Error.WriteLineAsync(result.Message ?? CliText.Format("message.cli_marketplace.upgrade_failed", state.PluginId));
                exitCode = CliExitCodes.CommandFailed;
                continue;
            }

            changes.Add(ToChange(result, new ChangeMessage("Upgraded", "message.cli_marketplace.change.upgraded"), new ChangeMessage("Upgrade scheduled", "message.cli_marketplace.change.upgrade_scheduled")));
        }

        await WriteResultsAsync("upgrade", changes,
            exitCode == CliExitCodes.Success ? CliText.Get("message.cli_marketplace.up_to_date") : CliText.Get("message.cli_marketplace.no_upgrades"));
        return exitCode;
    }

    public async Task<CliExitCodes> SetEnabledAsync(string pluginId, bool enabled)
    {
        var plugin = pluginManager.AvailablePlugins.FirstOrDefault(candidate =>
            candidate.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin is null)
        {
            return await FailAsync(CliText.Format("message.cli_marketplace.plugin_missing", pluginId));
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        pluginManager.SavePluginEnabledStates([(plugin.Id, enabled)]);
        return await WriteResultAsync(enabled ? "enable" : "disable",
            new Change(plugin.Id, null, true, enabled ? new ChangeMessage("Enabled", "message.cli_marketplace.change.enabled") : new ChangeMessage("Disabled", "message.cli_marketplace.change.disabled")));
    }

    private IEnumerable<PluginInstallState> FindInstallations(string? id)
    {
        var all = states.GetInstallStates().Values;
        if (id is null)
        {
            return all;
        }

        var exact = all.FirstOrDefault(state => state.PluginId.Equals(id, StringComparison.OrdinalIgnoreCase));
        return exact is not null
            ? [exact]
            : all.Where(state => string.Equals(state.PackageId, id, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<PluginCatalogSnapshot?> ReadCatalogAsync(bool refresh = false)
    {
        var catalog = await loadCatalog(refresh, context.CancellationToken);
        if (catalog.IsOffline)
        {
            await console.Error.WriteLineAsync(catalog.CatalogDetail.Message);
        }

        foreach (var source in catalog.FailingSources)
        {
            await console.Error.WriteLineAsync($"{source.ManifestUri}: {source.Detail.Message}");
        }

        var failed = refresh
            ? catalog.IsOffline || catalog.FailingSources.Count > 0
            : catalog.Packages.Count == 0 && (catalog.IsOffline || catalog.HasTotalFailure);
        return failed ? null : catalog;
    }

    private Task<PluginInstallResult> StageAsync(MarketplaceRelease release) =>
        installer.StageInstallAsync(new PluginPackageRequest(
            release.FeedUri.AbsoluteUri, release.PackageId, release.Version.Normalized), context.CancellationToken);

    private static Change ToChange(PluginInstallResult result, ChangeMessage complete, ChangeMessage pending) =>
        new(result.State.PluginId, result.State.PendingVersion ?? result.State.ActiveVersion,
            result.State.RestartRequired, result.State.RestartRequired ? pending : complete);

    private Task<CliExitCodes> WriteInstallResultAsync(
        string command, PluginInstallResult result, ChangeMessage complete, ChangeMessage pending) =>
        result.IsSuccess
            ? WriteResultAsync(command, ToChange(result, complete, pending))
            : FailAsync(result.Message ?? CliText.Format("message.cli_marketplace.operation_failed", command, result.State.PluginId));

    private Task<CliExitCodes> ReportInstallationMatchAsync(string id, int count) =>
        FailAsync(count == 0
            ? CliText.Format("message.cli_marketplace.installation_missing", id)
            : CliText.Format("message.cli_marketplace.ambiguous_installation", id));

    private Task<CliExitCodes> WriteResultAsync(string command, Change change) =>
        WriteResultsAsync(command, [change], string.Empty);

    private async Task<CliExitCodes> WriteResultsAsync(
        string command, IReadOnlyList<Change> changes, string emptyMessage)
    {
        if (context.JsonOutput)
        {
            await console.Out.WriteJsonAsync(new { command = $"plugins {command}", changes = changes.Select(static change => new { change.PluginId, change.Version, change.RestartRequired, Message = change.Message.InvariantText }) }, context.Host.JsonOptions);
        }
        else if (changes.Count == 0)
        {
            await console.Out.WriteLineAsync(emptyMessage);
        }
        else
        {
            foreach (var change in changes)
            {
                var version = change.Version is null ? string.Empty : $" {change.Version}";
                var restart = change.RestartRequired ? CliText.Get("message.cli_marketplace.restart") : string.Empty;
                await console.Out.WriteLineAsync($"{CliText.Get(change.Message.Key)} {change.PluginId}{version}.{restart}");
            }
        }

        return CliExitCodes.Success;
    }

    private async Task<CliExitCodes> FailAsync(string message)
    {
        await console.Error.WriteLineAsync(message);
        return CliExitCodes.CommandFailed;
    }

    private sealed record Change(string PluginId, string? Version, bool RestartRequired, ChangeMessage Message);

    private sealed record ChangeMessage(string InvariantText, string Key);
}

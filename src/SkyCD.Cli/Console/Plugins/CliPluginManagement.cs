using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Exceptions;
using SkyCD.Cli.Execution;
using SkyCD.Cli.Extensions;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using static System.Console;

namespace SkyCD.Cli.Console.Plugins;

internal sealed class CliPluginManagement(
    Func<bool, CancellationToken, Task<PluginCatalogSnapshot>> loadCatalog,
    IPluginPackageInstaller installer,
    IPluginInstallStateSource states,
    IPluginPackageUninstaller uninstaller,
    PluginManager pluginManager)
{
    internal static CliPluginManagement Current => Context.CreatePluginManagement?.Invoke()
        ?? throw new CliCommandContextMissingException();

    private static CliCommandExecutionContext Context =>
        CliCommandExecutionContextScope.Current ?? throw new CliCommandContextMissingException();

    public async Task<CliExitCodes> UpdateAsync()
    {
        var catalog = await ReadCatalogAsync(refresh: true);
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        var packageCount = catalog.Packages.Count;
        if (Context.JsonOutput)
        {
            await Out.WriteJsonAsync(new { command = "plugins update", packageCount }, Context.Host.JsonOptions);
        }
        else
        {
            await Out.WriteLineAsync($"Refreshed the Marketplace index ({packageCount} package entries).");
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

        if (Context.JsonOutput)
        {
            await Out.WriteJsonAsync(new { packages }, Context.Host.JsonOptions);
        }
        else if (packages.Length == 0)
        {
            await Out.WriteLineAsync("No Marketplace packages found.");
        }
        else
        {
            foreach (var package in packages)
            {
                await Out.WriteLineAsync($"{package.PackageId} ({package.Title}) {package.Version ?? "[no compatible release]"}");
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
                return await FailAsync($"'{existing.PluginId}' has a pending uninstall. Relaunch SkyCD before reinstalling.");
            }

            return await WriteResultAsync("install",
                new Change(existing.PluginId, existing.PendingVersion ?? existing.ActiveVersion, existing.RestartRequired,
                    existing.RestartRequired ? "Already scheduled for" : "Already installed"));
        }

        var catalog = await ReadCatalogAsync();
        if (catalog is null)
        {
            return CliExitCodes.CommandFailed;
        }

        if (catalog.FindBestRelease(packageId) is not { } release)
        {
            return await FailAsync($"No compatible Marketplace release found for '{packageId}'.");
        }

        return await WriteInstallResultAsync("install", await StageAsync(release),
            "Installed", "Installation scheduled");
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
            ? await installer.CancelPendingAsync(state.PluginId, Context.CancellationToken)
            : await uninstaller.UninstallAsync(state.PluginId, Context.CancellationToken);
        return await WriteInstallResultAsync("uninstall", result, "Uninstalled", "Uninstall scheduled");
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
            return await WriteResultsAsync("upgrade", [], "No Marketplace plugins installed.");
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
            Context.CancellationToken.ThrowIfCancellationRequested();
            if (state.IsUninstallPending)
            {
                if (pluginId is not null)
                {
                    return await FailAsync($"'{state.PluginId}' has a pending uninstall.");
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
                await Error.WriteLineAsync($"No compatible upgrade from the installed feed for '{state.PluginId}'.");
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
                await Error.WriteLineAsync(result.Message ?? $"Could not upgrade '{state.PluginId}'.");
                exitCode = CliExitCodes.CommandFailed;
                continue;
            }

            changes.Add(ToChange(result, "Upgraded", "Upgrade scheduled"));
        }

        await WriteResultsAsync("upgrade", changes,
            exitCode == CliExitCodes.Success ? "Marketplace plugins are up to date." : "No upgrades were applied.");
        return exitCode;
    }

    public async Task<CliExitCodes> SetEnabledAsync(string pluginId, bool enabled)
    {
        var plugin = pluginManager.AvailablePlugins.FirstOrDefault(candidate =>
            candidate.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin is null)
        {
            return await FailAsync($"Installed plugin '{pluginId}' was not found.");
        }

        Context.CancellationToken.ThrowIfCancellationRequested();
        pluginManager.SavePluginEnabledStates([(plugin.Id, enabled)]);
        return await WriteResultAsync(enabled ? "enable" : "disable",
            new Change(plugin.Id, null, true, enabled ? "Enabled" : "Disabled"));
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
        var catalog = await loadCatalog(refresh, Context.CancellationToken);
        if (catalog.IsOffline)
        {
            await Error.WriteLineAsync(catalog.CatalogDetail.Message);
        }

        foreach (var source in catalog.FailingSources)
        {
            await Error.WriteLineAsync($"{source.ManifestUri}: {source.Detail.Message}");
        }

        var failed = refresh
            ? catalog.IsOffline || catalog.FailingSources.Count > 0
            : catalog.Packages.Count == 0 && (catalog.IsOffline || catalog.HasTotalFailure);
        return failed ? null : catalog;
    }

    private Task<PluginInstallResult> StageAsync(MarketplaceRelease release) =>
        installer.StageInstallAsync(new PluginPackageRequest(
            release.FeedUri.AbsoluteUri, release.PackageId, release.Version.Normalized), Context.CancellationToken);

    private static Change ToChange(PluginInstallResult result, string complete, string pending) =>
        new(result.State.PluginId, result.State.PendingVersion ?? result.State.ActiveVersion,
            result.State.RestartRequired, result.State.RestartRequired ? pending : complete);

    private static Task<CliExitCodes> WriteInstallResultAsync(
        string command, PluginInstallResult result, string complete, string pending) =>
        result.IsSuccess
            ? WriteResultAsync(command, ToChange(result, complete, pending))
            : FailAsync(result.Message ?? $"Could not {command} '{result.State.PluginId}'.");

    private static Task<CliExitCodes> ReportInstallationMatchAsync(string id, int count) =>
        FailAsync(count == 0
            ? $"Marketplace installation '{id}' was not found."
            : $"Multiple installations match '{id}'. Specify the plugin ID.");

    private static Task<CliExitCodes> WriteResultAsync(string command, Change change) =>
        WriteResultsAsync(command, [change], string.Empty);

    private static async Task<CliExitCodes> WriteResultsAsync(
        string command, IReadOnlyList<Change> changes, string emptyMessage)
    {
        if (Context.JsonOutput)
        {
            await Out.WriteJsonAsync(new { command = $"plugins {command}", changes }, Context.Host.JsonOptions);
        }
        else if (changes.Count == 0)
        {
            await Out.WriteLineAsync(emptyMessage);
        }
        else
        {
            foreach (var change in changes)
            {
                var version = change.Version is null ? string.Empty : $" {change.Version}";
                var restart = change.RestartRequired ? " Relaunch SkyCD to apply the change." : string.Empty;
                await Out.WriteLineAsync($"{change.Message} {change.PluginId}{version}.{restart}");
            }
        }

        return CliExitCodes.Success;
    }

    private static async Task<CliExitCodes> FailAsync(string message)
    {
        await Error.WriteLineAsync(message);
        return CliExitCodes.CommandFailed;
    }

    private sealed record Change(string PluginId, string? Version, bool RestartRequired, string Message);
}

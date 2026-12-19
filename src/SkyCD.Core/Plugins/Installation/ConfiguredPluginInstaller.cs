using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.Versioning;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Documents.Repository;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.ExternalRuntimes;

namespace SkyCD.Core.Plugins.Installation;

public sealed class ConfiguredPluginInstaller(
    AppOptionsDocumentRepository options,
    HostVersionProvider hostVersion,
    ILogger<PluginInstallService> logger,
    ExternalRuntimeService? runtimes = null)
    : IPluginPackageInstaller, IPluginInstallStateSource, IPluginPackageUninstaller
{
    private readonly ConcurrentDictionary<string, PluginInstallService> installers =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly PluginInstallService legacy = new(
        PluginServiceRegistrator.CreatePluginInstallLayout(hostVersion), hostVersion.Current, logger,
        runtimeOptions: PluginRuntimeProfile.Options, lifecycle: new PluginInstallLifecycle(runtimes));

    public Task<PluginInstallResult> StageInstallAsync(PluginPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var folders = GetConfiguredFolders();
        var path = GetConfiguredPath(folders);
        PluginInstallService installer;
        try
        {
            installer = GetSearchInstallers(folders).FirstOrDefault(candidate =>
                candidate.GetInstallStates().Values.Any(state =>
                    string.Equals(state.PackageId, request.NormalizedPackageId, StringComparison.OrdinalIgnoreCase)))
                ?? ForPath(path);
            path = installer.Layout.PluginRoot;
            foreach (var folder in folders)
            {
                new PluginInstallLayout(folder, installer.Layout.StagingRoot).EnsureStagingOutsidePluginRoot();
            }

            Directory.CreateDirectory(installer.Layout.PluginRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                             or ArgumentException or NotSupportedException)
        {
            logger.LogWarning(exception, "Could not create the configured plugin folder {PluginFolder}", path);
            var message = $"Could not create the configured plugin folder '{path}'. {exception.Message}";
            var state = PluginInstallState.NotInstalled(request.NormalizedPackageId) with
            {
                FailureReason = PluginInstallFailureReason.DestinationUnavailable,
                Error = message
            };
            return Task.FromResult(PluginInstallResult.Failure(state.FailureReason, message, state));
        }

        return installer.InstallFreshAsync(request, cancellationToken);
    }

    public async Task<IReadOnlyList<PluginInstallResult>> ApplyPendingAsync(
        CancellationToken cancellationToken = default)
    {
        var results = new List<PluginInstallResult>();
        foreach (var installer in GetSearchInstallers(GetConfiguredFolders()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.AddRange(await installer.ApplyPendingAsync(cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates()
    {
        var states = new Dictionary<string, PluginInstallState>(StringComparer.OrdinalIgnoreCase);
        foreach (var installer in GetSearchInstallers(GetConfiguredFolders()))
        {
            foreach (var (id, state) in installer.GetInstallStates())
            {
                states.TryAdd(id, state);
            }
        }

        return states;
    }

    public PluginInstallState GetInstallState(string pluginId) => ResolveOwner(pluginId).GetInstallState(pluginId);

    public Task<PluginInstallResult> CancelPendingAsync(string pluginId, CancellationToken cancellationToken = default) =>
        ResolveOwner(pluginId).CancelPendingAsync(pluginId, cancellationToken);

    public Task<PluginInstallResult> UninstallAsync(string pluginId, CancellationToken cancellationToken = default) =>
        ResolveOwner(pluginId).UninstallAsync(pluginId, cancellationToken);

    /// <summary>Every folder assembly discovery scans, including the legacy marketplace root.</summary>
    public IReadOnlyList<string> GetPluginRoots() =>
        PluginRootResolver.ResolveRoots(GetConfiguredPluginPath(), GetDefaultPluginPath());

    /// <summary>Deletes a folder that has no catalog receipt through the installer that owns the plugin root.</summary>
    public async Task<PluginInstallResult> UninstallExternalFolderAsync(string pluginId, string folder,
        CancellationToken cancellationToken = default)
    {
        var owner = GetSearchInstallers(GetConfiguredFolders()).FirstOrDefault(installer =>
            installer.Layout.IsDirectChildOfPluginRoot(folder));
        if (owner is null)
        {
            return PluginInstallResult.Failure(PluginInstallFailureReason.UnsafeInstallPath,
                "The plugin folder is outside the configured plugin folders.",
                PluginInstallState.NotInstalled(pluginId));
        }

        return await owner.UninstallExternalFolderAsync(pluginId, folder, cancellationToken).ConfigureAwait(false);
    }

    private PluginInstallService ResolveOwner(string pluginId) =>
        GetSearchInstallers(GetConfiguredFolders()).FirstOrDefault(installer =>
            installer.GetInstallState(pluginId).Status != PluginInstallOperationStatus.NotInstalled) ?? legacy;

    private static string GetConfiguredPath(string[] folders) =>
        folders.Length == 0 ? GetDefaultPluginPath() : folders[0];

    private static string GetDefaultPluginPath() => Path.Combine(AppContext.BaseDirectory, "Plugins");

    private string? GetConfiguredPluginPath() => options.GetOrCreateAppOptions().PluginPath;

    private string[] GetConfiguredFolders() =>
        PluginRootResolver.SplitConfiguredRoots(GetConfiguredPluginPath()).ToArray();

    private IEnumerable<PluginInstallService> GetSearchInstallers(string[] folders)
    {
        var seen = new HashSet<PluginInstallService>();
        var paths = folders.Length == 0 ? [GetConfiguredPath(folders)] : folders;
        foreach (var path in paths)
        {
            if (TryForPath(path) is { } installer && seen.Add(installer))
            {
                yield return installer;
            }
        }

        if (seen.Add(legacy))
        {
            yield return legacy;
        }
    }

    private PluginInstallService? TryForPath(string path)
    {
        try
        {
            return ForPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private PluginInstallService ForPath(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(root) is null)
        {
            throw new ArgumentException("Choose a folder below the drive root so staged packages stay outside discovery.");
        }

        if (installers.Comparer.Equals(root, legacy.Layout.PluginRoot))
        {
            return legacy;
        }

        return installers.GetOrAdd(root, destination => new PluginInstallService(
            new PluginInstallLayout(destination, Path.Combine(destination + ".skycd-staging",
                hostVersion.Current.ToString())), hostVersion.Current, logger,
            runtimeOptions: PluginRuntimeProfile.Options, lifecycle: new PluginInstallLifecycle(runtimes)));
    }
}

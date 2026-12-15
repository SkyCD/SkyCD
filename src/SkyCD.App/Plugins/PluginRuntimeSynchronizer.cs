using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.Versioning;
using SkyCD.Plugin.Runtime.Activation;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Plugins;

/// <summary>
/// Applies staged installs, re-discovers the plugin folder and returns the file-format facade of the
/// resulting plugin runtime, so Open and Save As gates follow the plugins that are enabled right now.
/// </summary>
/// <remarks>
/// Capability managers live in the plugin runtime container, which is rebuilt on every synchronisation.
/// Hosts must use the facade returned here instead of a constructor-injected instance, because the host
/// container keeps an empty one that never sees plugin capabilities.
/// </remarks>
public sealed class PluginRuntimeSynchronizer(
    PluginManager pluginManager,
    IPluginPackageInstaller installer,
    HostVersionProvider hostVersionProvider)
{
    /// <summary>
    /// Activates marketplace installs staged during this session before the next discovery, because a
    /// staged package is invisible to assembly discovery until it is applied.
    /// </summary>
    public Task ApplyPendingInstallsAsync(CancellationToken cancellationToken = default)
    {
        return PluginServiceRegistrator.ApplyPendingOperationsBeforeDiscoveryAsync(installer, cancellationToken);
    }

    internal void ApplyPendingInstallsAtStartup()
    {
        // The Avalonia dispatcher has not started yet. Installer continuations must run independently of it.
        Task.Run(() => ApplyPendingInstallsAsync()).GetAwaiter().GetResult();
    }

    /// <summary>Re-discovers plugins from the configured folder and rebuilds the plugin runtime services.</summary>
    public FileFormatManager Synchronize(string? configuredPluginPath)
    {
        DiscoverPlugins(configuredPluginPath);

        ReinjectHostApis();
        return ServiceProvider.Resolve<FileFormatManager>();
    }

    internal void DiscoverPlugins(string? configuredPluginPath) =>
        pluginManager.ApplyDiscovery(BuildDiscovery(configuredPluginPath));

    /// <summary>Builds a discovery snapshot with the same folder fallback for startup and Options.</summary>
    internal PluginDiscovery BuildDiscovery(string? configuredPluginPath, CancellationToken cancellationToken = default) =>
        pluginManager.BuildDiscovery(IncludeLegacyMarketplaceFolder(ResolveDiscoveryPath(configuredPluginPath)),
            hostVersionProvider.Current, cancellationToken);

    /// <summary>
    /// Re-registers the plugin runtime and hands the fresh capability instances their host APIs again.
    /// Re-discovery builds new instances, so every path that calls <c>Discover</c> — synchronisation and
    /// the Options plugin list alike — must follow it with this before the capabilities are used.
    /// </summary>
    public void ReinjectHostApis()
    {
        ServiceProvider.ReregisterPluginsService();
        // Without re-injection the fresh instances would resolve from the new container without the host
        // APIs (catalog repository, dialogs, storage) they depend on.
        (Application.Current as App)?.InitializePluginConsumers(pluginManager);
        ActivatePlugins(pluginManager);
    }

    /// <summary>
    /// Applies persisted settings before starting capabilities of the current discovery pass.
    /// Discovery rebuilds instances, so the pass before the swap is stopped and the new one started.
    /// </summary>
    public static void ActivatePlugins(PluginManager pluginManager)
    {
        ArgumentNullException.ThrowIfNull(pluginManager);
        ActivatePlugins(pluginManager, ServiceProvider.Resolve<PluginConfigurationManager>(),
            ServiceProvider.Resolve<PluginActivationService>());
    }

    internal static void ActivatePlugins(PluginManager pluginManager, PluginConfigurationManager configuration,
        PluginActivationService activation)
    {
        configuration.RefreshConsumers();
        Task.Run(() => activation.ApplyAsync(pluginManager.Plugins))
            .GetAwaiter()
            .GetResult();
    }

    /// <summary>Stops every activated plugin capability during host shutdown.</summary>
    public static void DeactivatePlugins()
    {
        var activation = ServiceProvider.Resolve<PluginActivationService>();
        Task.Run(() => activation.DeactivateAllAsync())
            .GetAwaiter()
            .GetResult();
    }

    /// <summary>Pushes readable, writable and export format availability of <paramref name="manager"/> to the menus.</summary>
    public static void PushAvailability(MainWindowViewModel? viewModel, FileFormatManager manager)
    {
        viewModel?.SetFileFormatAvailability(
            manager.GetOpenFormats().Count > 0,
            manager.GetCatalogSaveFormats().Count > 0,
            manager.GetRewritableFormats().Count > 0);
        viewModel?.SetExportAvailability(manager.GetExportFormats().Count > 0);
    }

    /// <summary>Configured plugin folder when it exists, otherwise the first host default that does.</summary>
    public static string ResolveDiscoveryPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && configuredPath
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(Directory.Exists))
        {
            return configuredPath;
        }

        var baseDirPlugins = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Plugins"));
        if (Directory.Exists(baseDirPlugins))
        {
            return baseDirPlugins;
        }

        var current = Directory.GetCurrentDirectory();
        var repoPlugins = Path.GetFullPath(Path.Combine(current, "Plugins"));
        if (Directory.Exists(repoPlugins))
        {
            return repoPlugins;
        }

        return configuredPath ?? string.Empty;
    }

    private static string IncludeLegacyMarketplaceFolder(string? configuredPath)
    {
        var legacy = PluginServiceRegistrator.CreatePluginInstallLayout().PluginRoot;
        return Directory.Exists(legacy)
            ? string.Join(Path.PathSeparator, configuredPath, legacy)
            : configuredPath ?? string.Empty;
    }
}

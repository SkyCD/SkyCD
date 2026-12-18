using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Discovery;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Creates isolated Options drafts and persists typed settings only when the host accepts them.</summary>
public sealed class PluginConfigurationManager(PluginManager pluginManager, PluginConfigurationStore store)
{
    /// <summary>Lists enabled configuration plugins, or all available plugins for pending Options toggles.</summary>
    public IReadOnlyList<PluginConfigurationRegistration> GetRegistrations(bool includeDisabled = false)
    {
        var enabledIds = includeDisabled
            ? null
            : pluginManager.GetPluginDescriptors().Where(p => p.IsEnabled)
                .Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registrations = new List<PluginConfigurationRegistration>();
        foreach (var plugin in pluginManager.AvailablePlugins)
        {
            if (enabledIds is not null && !enabledIds.Contains(plugin.Id))
            {
                continue;
            }

            var capability = PluginConfigurationReflection.FindConfigurationCapability(plugin, out var settingsType);
            if (capability is null)
            {
                continue;
            }

            try
            {
                var index = 0;
                foreach (var descriptor in PluginConfigurationReflection.GetConfigurations(capability, settingsType))
                {
                    registrations.Add(new PluginConfigurationRegistration(plugin.Id, plugin.Name, descriptor, index++));
                }
            }
            catch (Exception exception)
            {
                // A stale plugin can throw binding errors while reading its own descriptors; isolate it so
                // the remaining plugins still register and the Options dialog stays usable.
                PluginFailure.Publish(capability.GetType(), "configure", exception);
            }
        }

        return registrations
            .OrderBy(p => p.PluginName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.PluginId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Descriptor.Order)
            .ThenBy(p => p.DescriptorIndex).ToArray();
    }

    /// <summary>Loads stored settings into a new typed draft without creating UI or persisting anything.</summary>
    public Task<PluginConfigurationOutcome> CreatePageAsync(string pluginId, string configurationId, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var resolved = ResolveCapability(pluginId);
        if (resolved is null || !OffersConfiguration(resolved.Value.Capability,
                resolved.Value.SettingsType, configurationId))
        {
            return Task.FromResult(new PluginConfigurationOutcome
            {
                Status = PluginConfigurationStatus.NotSupported,
                Error = $"Plugin '{pluginId}' does not provide a configuration page '{configurationId}'."
            });
        }

        var capability = resolved.Value.Capability;
        var settingsType = resolved.Value.SettingsType;
        return RunAsync(pluginId, capability.GetType(), async token =>
        {
            var settings = store.GetSnapshot(pluginId, settingsType);
            Task<object>? pageTask = null;
            try
            {
                pageTask = PluginConfigurationReflection.CreatePageAsync(capability, settingsType,
                    configurationId, settings, token);
                var page = await pageTask.WaitAsync(token);
                return new PluginConfigurationOutcome
                {
                    Status = PluginConfigurationStatus.Succeeded,
                    Page = new PluginConfigurationPageSession(page, settingsType, settings),
                    Settings = settings
                };
            }
            catch (OperationCanceledException)
            {
                // An uncooperative asynchronous plugin can finish after the host timeout/close.
                if (pageTask is not null)
                {
                    _ = DisposeAbandonedPageAsync(pageTask, settingsType);
                }

                throw;
            }
        }, timeout, cancellationToken);
    }

    /// <summary>Validates and snapshots a typed draft. Does not persist or apply values.</summary>
    public Task<PluginConfigurationOutcome> AcceptPageAsync(string pluginId, PluginConfigurationPageSession page,
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var type = ResolveCapability(pluginId)?.Capability.GetType() ?? page.GetType();
        return RunAsync(pluginId, type, async token =>
        {
            var result = await page.AcceptAsync(token).WaitAsync(token);
            return new PluginConfigurationOutcome
            {
                Status = !result.Success ? PluginConfigurationStatus.Failed : result.Canceled
                    ? PluginConfigurationStatus.Canceled : PluginConfigurationStatus.Succeeded,
                Settings = result.Settings,
                Error = result.Success ? null : result.Error ?? "The plugin configuration failed."
            };
        }, timeout, cancellationToken);
    }

    /// <summary>
    /// Persists an already validated batch. Headless hosts can also use the store directly.
    /// Consumer failures are reported independently: persisted values remain authoritative.
    /// </summary>
    public void SaveSettings(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings)
    {
        _ = SaveSettings(settings, static () => true);
    }

    /// <summary>Persists a typed settings batch only when its deferred external settings commit succeeds.</summary>
    public bool SaveSettings(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings,
        Func<bool> commitDeferredSettings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(commitDeferredSettings);
        try
        {
            store.SaveBatch(settings, () =>
            {
                if (!commitDeferredSettings()) throw new PluginSettingsCommitRejectedException();
            });
        }
        catch (PluginSettingsCommitRejectedException)
        {
            return false;
        }

        foreach (var plugin in pluginManager.AvailablePlugins)
        {
            if (!settings.ContainsKey(plugin.Id))
            {
                continue;
            }

            ApplyConsumers(plugin);
        }

        return true;
    }

    /// <summary>Refreshes newly discovered enabled consumers after the host rebuilds runtime registrations.</summary>
    public void RefreshConsumers()
    {
        foreach (var plugin in pluginManager.Plugins)
        {
            ApplyConsumers(plugin);
        }
    }

    private void ApplyConsumers(DiscoveredPlugin plugin)
    {
        foreach (var capability in plugin.Capabilities)
        {
            foreach (var settingsType in PluginConfigurationReflection.GetConsumerContracts(capability.GetType()))
            {
                try
                {
                    var snapshot = store.GetSnapshot(plugin.Id, settingsType);
                    PluginConfigurationReflection.ApplySettings(capability, settingsType, snapshot.ToObject());
                }
                catch (Exception exception)
                {
                    PluginFailure.Publish(capability.GetType(), "configure", exception);
                }
            }
        }
    }

    private static async Task<PluginConfigurationOutcome> RunAsync(string pluginId, Type type,
        Func<CancellationToken, Task<PluginConfigurationOutcome>> operation, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        try { return await operation(linkedCts.Token); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested)
        {
            PluginFailure.Publish(type, "configure", exception);
            return new PluginConfigurationOutcome
            {
                Status = PluginConfigurationStatus.TimedOut,
                Error = $"Configuration of plugin '{pluginId}' timed out."
            };
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(type, "configure", exception);
            return new PluginConfigurationOutcome
            {
                Status = PluginConfigurationStatus.Failed,
                Error = "The plugin configuration failed."
            };
        }
    }

    private static async Task DisposeAbandonedPageAsync(Task<object> task, Type settingsType)
    {
        try { PluginConfigurationReflection.DisposePage(await task, settingsType); }
        catch (Exception exception) { PluginFailure.Publish(typeof(PluginConfigurationPageSession), "configure", exception); }
    }

    private (IPluginCapability Capability, Type SettingsType)? ResolveCapability(string? pluginId)
    {
        foreach (var plugin in pluginManager.AvailablePlugins)
        {
            if (!plugin.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var capability = PluginConfigurationReflection.FindConfigurationCapability(plugin, out var settingsType);
            if (capability is not null)
            {
                return (capability, settingsType);
            }
        }

        return null;
    }

    private static bool OffersConfiguration(IPluginCapability capability, Type settingsType, string configurationId)
    {
        try
        {
            return PluginConfigurationReflection.GetConfigurations(capability, settingsType)
                .Any(descriptor =>
                    descriptor.ConfigurationId.Equals(configurationId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(capability.GetType(), "configure", exception);
            return false;
        }
    }
}

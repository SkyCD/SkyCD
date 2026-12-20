using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Discovers plugin-owned configuration pages and manages their editable sessions.</summary>
public sealed class PluginConfigurationManager(PluginManager pluginManager)
{
    public IReadOnlyList<PluginConfigurationRegistration> GetRegistrations(bool includeDisabled = false)
    {
        var enabledIds = includeDisabled ? null : pluginManager.GetPluginDescriptors().Where(p => p.IsEnabled)
            .Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registrations = new List<PluginConfigurationRegistration>();
        foreach (var plugin in pluginManager.AvailablePlugins)
        {
            if (enabledIds is not null && !enabledIds.Contains(plugin.Id)) continue;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var capability in plugin.Capabilities.OfType<IPluginConfigurationCapability>())
            {
                try
                {
                    var index = 0;
                    foreach (var (id, page) in capability.ConfigurationPages)
                    {
                        if (ids.Add(id)) registrations.Add(new(plugin.Id, plugin.Name, id, page, index++));
                    }
                }
                catch (Exception exception) { PluginFailure.Publish(capability.GetType(), "configure", exception); }
            }
        }
        return registrations.OrderBy(p => p.PluginName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.PluginId, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Page.Order)
            .ThenBy(p => p.DescriptorIndex).ToArray();
    }

    public Task<PluginConfigurationOutcome> CreatePageAsync(string pluginId, string configurationId, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var registration = GetRegistrations(includeDisabled: true).FirstOrDefault(candidate =>
            string.Equals(candidate.PluginId, pluginId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.ConfigurationId, configurationId, StringComparison.OrdinalIgnoreCase));
        if (registration is null) return Task.FromResult(new PluginConfigurationOutcome { Status = PluginConfigurationStatus.NotSupported, Error = $"Plugin '{pluginId}' does not provide a configuration page '{configurationId}'." });
        return RunAsync(pluginId, registration.Page.GetType(), async token =>
        {
            var task = registration.Page.CreatePageAsync(token);
            try
            {
                return new PluginConfigurationOutcome { Status = PluginConfigurationStatus.Succeeded, Page = new(await task.WaitAsync(token)) };
            }
            catch (OperationCanceledException)
            {
                _ = DisposeAbandonedPageAsync(task);
                throw;
            }
        }, timeout, cancellationToken);
    }

    public Task<PluginConfigurationOutcome> ValidatePageAsync(string pluginId, PluginConfigurationPageSession page,
        TimeSpan timeout, CancellationToken cancellationToken = default) =>
        RunAsync(pluginId, page.GetType(), async token => new PluginConfigurationOutcome
        {
            Status = await page.ValidateAsync(token).WaitAsync(token) ? PluginConfigurationStatus.Succeeded : PluginConfigurationStatus.Failed
        }, timeout, cancellationToken);

    public Task<PluginConfigurationOutcome> CommitPageAsync(string pluginId, PluginConfigurationPageSession page,
        TimeSpan timeout, CancellationToken cancellationToken = default) =>
        RunAsync(pluginId, page.GetType(), async token =>
        {
            await page.CommitAsync(token);
            return new PluginConfigurationOutcome { Status = PluginConfigurationStatus.Succeeded };
        }, timeout, cancellationToken);

    private static async Task DisposeAbandonedPageAsync(Task<IPluginConfigurationPageInstance> task)
    {
        try { (await task.ConfigureAwait(false)).Dispose(); }
        catch (Exception exception) { PluginFailure.Publish(typeof(PluginConfigurationPageSession), "configure", exception); }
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

}

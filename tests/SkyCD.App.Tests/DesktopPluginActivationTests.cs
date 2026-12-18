using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.Plugins;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed class DesktopPluginActivationTests
{
    [Fact]
    public async Task DesktopActivationAppliesSavedSettingsBeforeStartingEnabledCapabilities()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var store = new PluginConfigurationStore(repositories.For<PluginConfigurationDocument>());
        var configuration = new PluginConfigurationManager(manager, store);
        var stops = new List<string>();
        var appWorker = new AppWorker(stops);
        var backgroundServices = new AppBackgroundServiceHost([appWorker]);
        var activation = new PluginActivationService(backgroundServices);
        var enabled = new SettingsAwareCapability { OnStop = () => stops.Add("plugin") };
        var disabled = new SettingsAwareCapability();
        store.SaveSettings("test.enabled", new Dictionary<string, string?> { ["backend"] = "ai:saved" });
        store.SaveSettings("test.disabled", new Dictionary<string, string?> { ["backend"] = "ai:disabled" });
        var discovery = new PluginDiscovery([Plugin("test.enabled", enabled), Plugin("test.disabled", disabled)], []);
        manager.ApplyDiscovery(discovery);
        manager.SavePluginEnabledStates([("test.enabled", true), ("test.disabled", false)]);
        manager.ApplyDiscovery(discovery);

        await backgroundServices.StartAsync(CancellationToken.None);
        try
        {
            PluginRuntimeSynchronizer.ActivatePlugins(manager, configuration, activation);

            Assert.Equal("ai:saved", enabled.BackendAtActivation);
            Assert.Null(disabled.Backend);
            Assert.Equal(1, activation.ActiveCount);
        }
        finally
        {
            await backgroundServices.StopAsync(CancellationToken.None);
        }

        Assert.Equal(["plugin", "host"], stops);
        Assert.Equal(0, activation.ActiveCount);
    }

    private sealed class AppWorker(List<string> stops) : IAppBackgroundService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken)
        {
            stops.Add("host");
            return Task.CompletedTask;
        }
    }

    private static DiscoveredPlugin Plugin(string id, SettingsAwareCapability capability) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0),
        MinHostVersion = new Version(3, 0),
        FileName = id + ".dll",
        Capabilities = [capability]
    };

    private sealed class SettingsAwareSettings : IModel
    {
        public string? Backend { get; set; }
    }

    private sealed class SettingsAwareCapability : IPluginSettingsConsumer<SettingsAwareSettings>, IActivatablePluginCapability
    {
        public Action? OnStop { get; init; }

        public string? Backend { get; private set; }

        public string? BackendAtActivation { get; private set; }

        public void ApplySettings(SettingsAwareSettings settings) => Backend = settings.Backend;

        public Task ActivateAsync(CancellationToken cancellationToken = default)
        {
            BackendAtActivation = Backend;
            return Task.CompletedTask;
        }

        public Task DeactivateAsync(CancellationToken cancellationToken = default)
        {
            OnStop?.Invoke();
            return Task.CompletedTask;
        }
    }
}

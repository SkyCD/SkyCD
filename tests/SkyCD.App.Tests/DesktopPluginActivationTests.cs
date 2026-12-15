using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.Plugins;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Activation;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.TestSupport;
using Xunit;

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
        var activation = new PluginActivationService();
        var enabled = new SettingsAwareCapability();
        var disabled = new SettingsAwareCapability();
        store.SaveSettings("test.enabled", new Dictionary<string, string?> { ["backend"] = "ai:saved" });
        store.SaveSettings("test.disabled", new Dictionary<string, string?> { ["backend"] = "ai:disabled" });
        var discovery = new PluginDiscovery([Plugin("test.enabled", enabled), Plugin("test.disabled", disabled)], []);
        manager.ApplyDiscovery(discovery);
        manager.SavePluginEnabledStates([("test.enabled", true), ("test.disabled", false)]);
        manager.ApplyDiscovery(discovery);

        try
        {
            PluginRuntimeSynchronizer.ActivatePlugins(manager, configuration, activation);

            Assert.Equal("ai:saved", enabled.BackendAtActivation);
            Assert.Null(disabled.Backend);
            Assert.Equal(1, activation.ActiveCount);
        }
        finally
        {
            await activation.DeactivateAllAsync();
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

    private sealed class SettingsAwareCapability : IPluginSettingsConsumer, IActivatablePluginCapability
    {
        public string? Backend { get; private set; }

        public string? BackendAtActivation { get; private set; }

        public void ApplySettings(IReadOnlyDictionary<string, string?> settings) =>
            Backend = settings.GetValueOrDefault("backend");

        public Task ActivateAsync(CancellationToken cancellationToken = default)
        {
            BackendAtActivation = Backend;
            return Task.CompletedTask;
        }

        public Task DeactivateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

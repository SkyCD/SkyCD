using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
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
using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI.Configuration;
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
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Default), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var store = new PluginConfigurationStore(repositories.For<PluginConfigurationDocument>());
        var stops = new List<string>();
        var appWorker = new AppWorker(stops);
        var backgroundServices = new AppBackgroundServiceHost([appWorker]);
        var activation = new PluginActivationService(backgroundServices);
        var storage = new SkyCD.Core.Storage.AppPluginStorageApiFactory(database);
        var enabled = new SettingsAwareCapability(storage.ForPlugin("test.enabled")) { OnStop = () => stops.Add("plugin") };
        var disabled = new SettingsAwareCapability(storage.ForPlugin("test.disabled"));
        store.SaveSettings("test.enabled", new Dictionary<string, string?> { ["backend"] = "ai:saved" });
        store.SaveSettings("test.disabled", new Dictionary<string, string?> { ["backend"] = "ai:disabled" });
        var discovery = new PluginDiscovery([Plugin("test.enabled", enabled), Plugin("test.disabled", disabled)], []);
        manager.ApplyDiscovery(discovery);
        manager.SavePluginEnabledStates([("test.enabled", true), ("test.disabled", false)]);
        manager.ApplyDiscovery(discovery);

        await backgroundServices.StartAsync(CancellationToken.None);
        try
        {
            PluginRuntimeSynchronizer.ActivatePlugins(manager, activation);

            await enabled.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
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
        MinHostVersion = new NuGetVersion(3, 0, 0),
        FileName = id + ".dll",
        Capabilities = [capability],
        BackgroundTasks = [new SettingsAwareTask(capability)]
    };

    private sealed class SettingsAwareCapability(SkyCD.SDK.Database.PluginData.IPluginDatabaseService storage) : IPluginCapability
    {
        public Action? OnStop { get; init; }
        public string? Backend { get; private set; }
        public string? BackendAtActivation { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void LoadSettings() => Backend = storage.GetSettingsCollection<Settings, string>().Get().Backend;
        private sealed class Settings : SkyCD.SDK.Database.Collections.IModel<string>
        {
            public string Id => "settings";
            public string? Backend { get; set; }
        }
    }

    private sealed class SettingsAwareTask(SettingsAwareCapability capability) : IBackgroundTask
    {
        public int RescheduleInterval => 0;

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            capability.LoadSettings();
            capability.BackendAtActivation = capability.Backend;
            capability.Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                capability.OnStop?.Invoke();
            }
        }
    }
}

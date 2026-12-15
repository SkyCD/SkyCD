using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using SkyCD.Plugin.Host.SettingsFixture;
using Xunit;

namespace SkyCD.Plugin.Host.Tests.Samples;

public sealed class ConfigurationCapabilityTests : IDisposable
{
    private readonly TestWorkspace workspace = new();
    private readonly string testDirectory;
    private readonly string pluginsDirectory;
    private readonly DatabaseManager databaseManager;
    private readonly RepositoryManager repositoryManager;
    private readonly PluginConfigurationStore configurationStore;
    private readonly PluginManager pluginManager;
    private readonly PluginConfigurationManager configurationManager;

    public ConfigurationCapabilityTests()
    {
        testDirectory = workspace.Root;
        pluginsDirectory = workspace.CreateDirectory("plugins");

        databaseManager = new DatabaseManager();
        databaseManager.Connect("default", Path.Combine(testDirectory, "db"));
        repositoryManager = new RepositoryManager(databaseManager);

        var configRepo = (IRepository<PluginConfigurationDocument>)repositoryManager.For<PluginConfigurationDocument>();
        configurationStore = new PluginConfigurationStore(configRepo);

        var pluginRepo = (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>();
        var assembliesFactory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        var pluginFactory = new DiscoveredPluginFactory();

        pluginManager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            assembliesFactory,
            pluginFactory,
            pluginRepo);

        configurationManager = new PluginConfigurationManager(pluginManager, configurationStore);
    }

    [Fact]
    public void SettingsFixture_HasExpectedDescriptor()
    {
        var plugin = new FixtureConfigurationCapability();

        Assert.Equal(FixtureConfigurationCapability.PageId, plugin.Configurations[0].ConfigurationId);
        Assert.Equal(FixtureConfigurationCapability.Title, plugin.Configurations[0].Title);
    }

    [Fact]
    public void PluginManager_DiscoversAndRegistersSettingsFixture()
    {
        CopyPluginAssembly(typeof(FixtureConfigurationCapability).Assembly);

        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        var registrations = configurationManager.GetRegistrations();

        Assert.Contains(registrations, r => r.PluginId == FixtureConfigurationCapability.Id);
        var registration = registrations.Single(r => r.PluginId == FixtureConfigurationCapability.Id);
        Assert.Equal(FixtureConfigurationCapability.Title, registration.Descriptor.Title);
        Assert.Equal(FixtureConfigurationCapability.PageId, registration.Descriptor.ConfigurationId);
    }

    [Fact]
    public void PluginManager_SkipsAssembly_WhenConfigurationCapabilityCannotBeRead()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);
        var testPluginId = typeof(TestStubConfigurationCapability).Assembly.GetName().Name!;
        TestStubConfigurationCapability.ThrowOnConfigurationRead = true;

        try
        {
            var exception = Record.Exception(() => pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0)));

            Assert.Null(exception);
            Assert.DoesNotContain(pluginManager.AvailablePlugins, plugin => plugin.Id == testPluginId);
            Assert.DoesNotContain(configurationManager.GetRegistrations(includeDisabled: true),
                registration => registration.PluginId == testPluginId);
        }
        finally
        {
            TestStubConfigurationCapability.ThrowOnConfigurationRead = false;
        }
    }

    [Fact]
    public void GetRegistrations_IsolatesDescriptorFailure_WithoutLosingOtherPlugins()
    {
        CopyPluginAssembly(typeof(FixtureConfigurationCapability).Assembly);
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);
        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        var testPluginId = typeof(TestStubConfigurationCapability).Assembly.GetName().Name!;
        Assert.Contains(configurationManager.GetRegistrations(includeDisabled: true),
            registration => registration.PluginId == testPluginId);

        PluginFailure? reportedFailure = null;
        void CaptureFailure(PluginFailure failure)
        {
            if (failure.PluginId == testPluginId && failure.Operation == "configure")
            {
                reportedFailure = failure;
            }
        }
        PluginFailure.Reported += CaptureFailure;
        TestStubConfigurationCapability.ThrowOnConfigurationRead = true;

        try
        {
            var registrations = configurationManager.GetRegistrations(includeDisabled: true);

            Assert.DoesNotContain(registrations, registration => registration.PluginId == testPluginId);
            Assert.Contains(registrations, registration => registration.PluginId == FixtureConfigurationCapability.Id);
            Assert.NotNull(reportedFailure);
            Assert.Equal("configure", reportedFailure.Operation);
        }
        finally
        {
            TestStubConfigurationCapability.ThrowOnConfigurationRead = false;
            PluginFailure.Reported -= CaptureFailure;
        }
    }

    [Fact]
    public async Task PageSession_SavesSettings_WhenSuccessful()
    {
        CopyPluginAssembly(typeof(FixtureConfigurationCapability).Assembly);

        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        var outcome = await configurationManager.CreatePageAsync(FixtureConfigurationCapability.Id, FixtureConfigurationCapability.PageId, TimeSpan.FromSeconds(5));
        using var page = outcome.Page!;
        outcome = await configurationManager.AcceptPageAsync(FixtureConfigurationCapability.Id, page, TimeSpan.FromSeconds(5));

        Assert.Equal(PluginConfigurationStatus.Succeeded, outcome.Status);
        Assert.NotNull(outcome.Settings);
        Assert.Equal(FixtureConfigurationCapability.DefaultGreeting, outcome.Settings[FixtureConfigurationCapability.Greeting]);
        Assert.Equal(FixtureConfigurationCapability.DefaultSignature, outcome.Settings[FixtureConfigurationCapability.Signature]);

        Assert.Empty(configurationStore.GetSettings(FixtureConfigurationCapability.Id));
        configurationManager.SaveSettings(new Dictionary<string, IReadOnlyDictionary<string, string?>>
        {
            [FixtureConfigurationCapability.Id] = outcome.Settings
        });
        // Verify only explicit Save persists the draft.
        var persisted = configurationStore.GetSettings(FixtureConfigurationCapability.Id);
        Assert.Equal(FixtureConfigurationCapability.DefaultGreeting, persisted[FixtureConfigurationCapability.Greeting]);
        Assert.Equal(FixtureConfigurationCapability.DefaultSignature, persisted[FixtureConfigurationCapability.Signature]);
    }

    [Fact]
    public async Task PageSession_PassesExistingSettingsToPlugin()
    {
        CopyPluginAssembly(typeof(FixtureConfigurationCapability).Assembly);

        // Pre-seed configuration
        configurationStore.SaveSettings(FixtureConfigurationCapability.Id, new Dictionary<string, string?>
        {
            [FixtureConfigurationCapability.Greeting] = "Custom Greeting",
            [FixtureConfigurationCapability.Signature] = "Custom Signature"
        });

        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        var outcome = await configurationManager.CreatePageAsync(FixtureConfigurationCapability.Id, FixtureConfigurationCapability.PageId, TimeSpan.FromSeconds(5));
        using var page = outcome.Page!;
        outcome = await configurationManager.AcceptPageAsync(FixtureConfigurationCapability.Id, page, TimeSpan.FromSeconds(5));

        Assert.Equal(PluginConfigurationStatus.Succeeded, outcome.Status);
        Assert.NotNull(outcome.Settings);
        Assert.Equal("Custom Greeting", outcome.Settings[FixtureConfigurationCapability.Greeting]);
        Assert.Equal("Custom Signature", outcome.Settings[FixtureConfigurationCapability.Signature]);
    }

    [Fact]
    public async Task PageSession_DoesNotPersistSettings_WhenCanceled()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);

        var pluginId = typeof(TestStubConfigurationCapability).Assembly.GetName().Name!;
        // Pre-seed settings
        configurationStore.SaveSettings(pluginId, new Dictionary<string, string?>
        {
            ["greeting"] = "Original Greeting"
        });

        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        // Use test plugin with canceling capability
        TestStubConfigurationCapability.Mode = TestStubMode.Cancel;

        var outcome = await configurationManager.CreatePageAsync(pluginId, "tests.sample.config", TimeSpan.FromSeconds(5));
        using var page = outcome.Page!;
        outcome = await configurationManager.AcceptPageAsync(pluginId, page, TimeSpan.FromSeconds(5));

        Assert.Equal(PluginConfigurationStatus.Canceled, outcome.Status);

        // Settings should remain unchanged
        var persisted = configurationStore.GetSettings(pluginId);
        Assert.Equal("Original Greeting", persisted["greeting"]);
    }

    [Fact]
    public async Task PageSession_ReturnsNotSupported_ForUnsupportedPlugin()
    {
        CopyPluginAssembly(typeof(FixtureConfigurationCapability).Assembly);

        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

        var outcome = await configurationManager.CreatePageAsync("SkyCD.Plugin.Unsupported", "unsupported.page", TimeSpan.FromSeconds(5));

        Assert.Equal(PluginConfigurationStatus.NotSupported, outcome.Status);
        Assert.Contains("does not provide a configuration page", outcome.Error);
    }

    [Fact]
    public async Task PageSession_SurfacesPluginFailures_WithoutCrashingHost()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);

        var pluginId = typeof(TestStubConfigurationCapability).Assembly.GetName().Name!;
        TestStubConfigurationCapability.Mode = TestStubMode.Throw;

        PluginFailure? reportedFailure = null;
        void CaptureFailure(PluginFailure failure)
        {
            if (failure.PluginId == pluginId && failure.Operation == "configure")
            {
                reportedFailure = failure;
            }
        }
        PluginFailure.Reported += CaptureFailure;

        try
        {
            pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

            var outcome = await configurationManager.CreatePageAsync(pluginId, "tests.sample.config", TimeSpan.FromSeconds(5));

            Assert.Equal(PluginConfigurationStatus.Failed, outcome.Status);
            Assert.NotNull(reportedFailure);
            Assert.Equal("configure", reportedFailure.Operation);
        }
        finally
        {
            PluginFailure.Reported -= CaptureFailure;
        }
    }

    [Fact]
    public async Task PageSession_SurfacesPluginTimeout_WithoutCrashingHost()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);

        var pluginId = typeof(TestStubConfigurationCapability).Assembly.GetName().Name!;
        TestStubConfigurationCapability.Mode = TestStubMode.Delay;

        PluginFailure? reportedFailure = null;
        void CaptureFailure(PluginFailure failure)
        {
            if (failure.PluginId == pluginId && failure.Operation == "configure")
            {
                reportedFailure = failure;
            }
        }
        PluginFailure.Reported += CaptureFailure;

        try
        {
            pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));

            var outcome = await configurationManager.CreatePageAsync(pluginId, "tests.sample.config", TimeSpan.FromMilliseconds(50));

            Assert.Equal(PluginConfigurationStatus.TimedOut, outcome.Status);
            Assert.NotNull(reportedFailure);
            Assert.Equal("configure", reportedFailure.Operation);
        }
        finally
        {
            PluginFailure.Reported -= CaptureFailure;
        }
    }

    [Fact]
    public void DiscoveredPluginFactory_DiscoversConfigurationCapabilityFromAssembly()
    {
        var factory = new DiscoveredPluginFactory();
        var discovered = factory.BuildFromAssembly(typeof(FixtureConfigurationCapability).Assembly);

        Assert.NotNull(discovered);
        var configCapability = Assert.Single(discovered.Capabilities.OfType<IPluginConfigurationCapability>());
        Assert.Equal(FixtureConfigurationCapability.PageId, configCapability.Configurations[0].ConfigurationId);
    }

    [Fact]
    public void PluginConfigurationStore_ClearSettings_RemovesPersistedSettings()
    {
        configurationStore.SaveSettings("test.plugin", new Dictionary<string, string?>
        {
            ["key1"] = "val1",
            ["key2"] = "val2"
        });

        var stored = configurationStore.GetSettings("test.plugin");
        Assert.Equal(2, stored.Count);

        configurationStore.ClearSettings("test.plugin");

        var empty = configurationStore.GetSettings("test.plugin");
        Assert.Empty(empty);
    }

    [Fact]
    public async Task PageSession_CallerCancellationPropagatesWithoutSaving()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);
        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));
        TestStubConfigurationCapability.Mode = TestStubMode.Delay;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => configurationManager.CreatePageAsync(
            typeof(TestStubConfigurationCapability).Assembly.GetName().Name!, "tests.sample.config", TimeSpan.FromSeconds(5), cancellation.Token));
    }

    [Fact]
    public async Task PageSession_TimeoutDisposesLatePageFromCancellationIgnoringPlugin()
    {
        CopyPluginAssembly(typeof(TestStubConfigurationCapability).Assembly);
        pluginManager.Discover(pluginsDirectory, new Version(3, 0, 0));
        TestStubConfigurationCapability.Mode = TestStubMode.Deferred;
        var deferred = new TaskCompletionSource<PluginConfigurationPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        TestStubConfigurationCapability.DeferredPage = deferred.Task;
        var outcome = await configurationManager.CreatePageAsync(typeof(TestStubConfigurationCapability).Assembly.GetName().Name!,
            "tests.sample.config", TimeSpan.FromMilliseconds(50));
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        deferred.SetResult(new PluginConfigurationPage(() => new object(),
            _ => Task.FromResult(new PluginConfigurationResult { Success = true }), () => disposed.SetResult()));
        await disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PluginConfigurationStatus.TimedOut, outcome.Status);
        Assert.Empty(configurationStore.GetSettings(typeof(TestStubConfigurationCapability).Assembly.GetName().Name!));
    }

    [Fact]
    public void Store_BatchFailureRollsBackEarlierWrites()
    {
        configurationStore.SaveSettings("first", new Dictionary<string, string?> { ["value"] = "original" });
        Assert.Throws<ArgumentException>(() => configurationStore.SaveBatch(
            new Dictionary<string, IReadOnlyDictionary<string, string?>>
            {
                ["first"] = new Dictionary<string, string?> { ["value"] = "changed" },
                [""] = new Dictionary<string, string?> { ["value"] = "invalid plugin id" }
            }));
        Assert.Equal("original", configurationStore.GetSettings("first")["value"]);
    }

    [Fact]
    public async Task Page_DisposeWithoutContentOrAccept_IsHeadlessAndDoesNotSave()
    {
        var plugin = new FixtureConfigurationCapability();
        using var page = await plugin.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = plugin.Configurations[0].ConfigurationId,
            CurrentSettings = new Dictionary<string, string?> { ["greeting"] = "draft" }
        });
        page.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { _ = page.AcceptAsync(); });
        Assert.Empty(configurationStore.GetSettings(FixtureConfigurationCapability.Id));
    }

    public void Dispose()
    {
        databaseManager.GetDatabase().Dispose();
        databaseManager.Dispose();
        workspace.Dispose();
    }

    private void CopyPluginAssembly(Assembly assembly)
    {
        var location = assembly.Location;
        var destination = Path.Combine(pluginsDirectory, Path.GetFileName(location));
        File.Copy(location, destination, overwrite: true);
    }
}

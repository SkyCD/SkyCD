using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Repository;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Logging;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace SkyCD.Plugin.Runtime.Tests;

public class PluginManagerTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    public void Dispose()
    {
        workspace.Dispose();
    }

    [Fact]
    public void BuildFromAssembly_ReturnsPluginAndCapabilities()
    {
        var factory = new DiscoveredPluginFactory();

        var target = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Contains(target.Capabilities, capability => capability is IMenuPluginCapability);
        Assert.Contains(target.Capabilities, capability => capability is IFileFormatPluginCapability);
        Assert.Contains(target.Capabilities, capability => capability is StandaloneFileFormatCapability);

        Assert.Equal("Runtime Test Plugin", target.Name);
        Assert.Equal(new Version(3, 0, 0), target.MinHostVersion);
    }

    [Fact]
    public void Discover_SkipsIncompatiblePlugin()
    {
        var root = workspace.CreateDirectory($"plugin-compat-{Guid.NewGuid():N}");

        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(root, Path.GetFileName(assemblyPath)), overwrite: true);

        var logger = new TestLogger<PluginManager>();
        var discovery = new PluginManager(
            logger,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(),
            CreatePluginRepository());
        discovery.Discover(root, new Version(2, 9, 0));

        Assert.Empty(discovery.Plugins);
        var incompatible = Assert.Single(discovery.GetPluginDescriptors());
        Assert.False(incompatible.IsAvailable);
        Assert.True(incompatible.IsHostIncompatible);
        Assert.True(incompatible.IsEnabled);
        Assert.Contains(logger.Entries, entry => entry.LogLevel == LogLevel.Warning &&
            entry.Message.Contains(incompatible.Id, StringComparison.Ordinal) &&
            entry.Message.Contains("2.9.0", StringComparison.Ordinal) &&
            entry.Message.Contains("3.0.0", StringComparison.Ordinal));

        discovery.Discover(root, new Version(3, 0, 0));
        Assert.Single(discovery.Plugins);
        Assert.False(Assert.Single(discovery.GetPluginDescriptors()).IsHostIncompatible);

        discovery.SavePluginEnabledStates([(incompatible.Id, false)]);
        discovery.Discover(workspace.CreateDirectory("empty-plugins"), new Version(3, 0, 0));
        var missing = Assert.Single(discovery.GetPluginDescriptors());
        Assert.False(missing.IsAvailable);
        Assert.False(missing.IsHostIncompatible);
        Assert.False(missing.IsEnabled);

        discovery.Discover(root, new Version(3, 0, 0));
        Assert.Empty(discovery.Plugins);
        Assert.True(Assert.Single(discovery.GetPluginDescriptors()).IsAvailable);
    }

    [Fact]
    public void BuildFromAssembly_UsesAssemblyMetadata()
    {
        var factory = new DiscoveredPluginFactory();

        var target = factory.BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Equal("tests.runtime.assembly-plugin", target.Id);
        Assert.Equal("Runtime Test Plugin", target.Name);
        Assert.Equal(Assembly.GetExecutingAssembly().GetName().Version, target.Version);
    }

    [Fact]
    public void Discover_PersistsPrimaryExtensionInDescriptor()
    {
        var root = workspace.CreateDirectory($"plugin-icon-{Guid.NewGuid():N}");

        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(root, Path.GetFileName(assemblyPath)), overwrite: true);

        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(),
            CreatePluginRepository());
        manager.Discover(root, new Version(3, 0, 0));

        var descriptor = Assert.Single(manager.GetPluginDescriptors());
        Assert.Equal("test", descriptor.PrimaryExtension);
    }

    [Fact]
    public void Discover_InitializesPluginLoggerBeforePublishingCapabilities()
    {
        using var provider = new RecordingProvider();
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Warning).AddProvider(provider));
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(),
            CreatePluginRepository(),
            factory);
        manager.RegisterBundledAssembly(Assembly.GetExecutingAssembly());

        PluginLogLevel? publishedLevel = null;
        manager.PluginsChanged += (_, _) =>
        {
            var capability = Assert.IsType<PluginDiscoveryCapabilityPlugin>(
                Assert.Single(manager.GetCapabilities<IPluginLoggerConsumer>()));
            publishedLevel = capability.Logger?.MinimumLevel;
        };
        manager.Discover(null, new Version(3, 0, 0));

        Assert.Equal(PluginLogLevel.Warning, publishedLevel);
        Assert.Equal("SkyCD.Plugins.tests.runtime.assembly-plugin.PluginDiscoveryCapabilityPlugin", provider.Category);
        Assert.Equal(new TestLogger<PluginManager>.LogEntry(LogLevel.Warning, "plugin warning"),
            Assert.Single(provider.Logger.Entries));
    }

    [Fact]
    public void BuildDiscovery_InjectsFilteredLoggerBeforeCapabilityConstructionCompletes()
    {
        using var provider = new RecordingProvider();
        using var factory = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Error)
            .AddFilter("SkyCD.Plugins.tests.runtime.assembly-plugin", LogLevel.Warning)
            .AddProvider(provider));
        var root = workspace.CreateDirectory("constructor-logger");
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(root, Path.GetFileName(assemblyPath)));
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(loggerFactory: factory),
            CreatePluginRepository());

        var discovery = manager.BuildDiscovery(root, new Version(3, 0, 0));

        Assert.Contains(Assert.Single(discovery.Discovered).Capabilities,
            capability => capability.GetType().FullName == typeof(ConstructorLoggingCapability).FullName);
        Assert.Equal("SkyCD.Plugins.tests.runtime.assembly-plugin", provider.Category);
        Assert.Equal(new TestLogger<PluginManager>.LogEntry(LogLevel.Warning, "constructor warning"),
            Assert.Single(provider.Logger.Entries));
    }

    private sealed class RecordingProvider : ILoggerProvider
    {
        public string? Category { get; private set; }

        public TestLogger<PluginManager> Logger { get; } = new();

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName)
        {
            Category = categoryName;
            return Logger;
        }

        public void Dispose()
        {
        }
    }

    private IRepository<PluginDocument> CreatePluginRepository()
    {
        var databaseManager = new DatabaseManager();
        var directory = workspace.CreateDirectory(Path.Combine("plugin-runtime-db", Guid.NewGuid().ToString("N")));
        databaseManager.Connect("default", directory);
        var repositoryManager = new RepositoryManager(databaseManager);
        return (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>();
    }
}

public sealed class PluginDiscoveryCapabilityPlugin : IMenuPluginCapability, IFileFormatPluginCapability, IPluginLoggerConsumer
{
    internal IPluginLogger? Logger { get; private set; }

    public void InitializeLogger(IPluginLogger logger)
    {
        Logger = logger;
        logger.Log(PluginLogLevel.Debug, "plugin debug");
        logger.Log(PluginLogLevel.Warning, "plugin warning");
    }

    public FileFormatDescriptor SupportedFormat =>
        new("test", "Test", [".test"], ["application/x-test"], true, false);

    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
    [
        new("tests.command", "Tests", "Tools")
    ];

    public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatReadResult { Success = true, Payload = new object() });

    public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatWriteResult { Success = false, Error = "Read-only test format." });
}

public sealed class StandaloneFileFormatCapability : IFileFormatPluginCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new("standalone", "Standalone", [".stand"], ["application/x-standalone"], CanRead: true, CanWrite: false);

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatReadResult { Success = true, Payload = "standalone" });

    public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatWriteResult { Success = false, Error = "Read-only." });
}

public sealed class ConstructorLoggingCapability : IPluginCapability
{
    public ConstructorLoggingCapability(SkyCD.SDK.Capabilities.Logging.ILogger logger,
        SkyCD.SDK.Capabilities.Ui.IHostDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        logger.Log(PluginLogLevel.Debug, "constructor debug");
        logger.Log(PluginLogLevel.Warning, "constructor warning");
    }
}

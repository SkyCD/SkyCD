using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;

using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;

using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Core.Tests;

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
        Assert.Contains(target.Capabilities, capability => capability is IFileReaderCapability);
        Assert.Contains(target.Capabilities, capability => capability is StandaloneFileFormatCapability);

        Assert.Equal("Runtime Test Plugin", target.Name);
        Assert.Equal(new NuGetVersion(3, 0, 0), target.MinHostVersion);
    }

    [Theory]
    [InlineData("2.9.0")]
    [InlineData("3.0.0-beta.2")]
    public void Discover_SkipsIncompatiblePlugin(string hostVersion)
    {
        var root = workspace.CreateDirectory($"plugin-compat-{Guid.NewGuid():N}");

        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(root, Path.GetFileName(assemblyPath)), overwrite: true);

        var logger = new TestLogger<PluginManager>();
        var discovery = new PluginManager(
            logger,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(),
            CreatePluginRepository());
        discovery.Discover(root, NuGetVersion.Parse(hostVersion));

        Assert.Empty(discovery.Plugins);
        var incompatible = Assert.Single(discovery.GetPluginDescriptors());
        Assert.False(incompatible.IsAvailable);
        Assert.True(incompatible.IsHostIncompatible);
        Assert.True(incompatible.IsEnabled);
        Assert.Contains(logger.Entries, entry => entry.LogLevel == LogLevel.Warning &&
            entry.Message.Contains(incompatible.Id, StringComparison.Ordinal) &&
            entry.Message.Contains(hostVersion, StringComparison.Ordinal) &&
            entry.Message.Contains("3.0.0", StringComparison.Ordinal));

        discovery.Discover(root, new NuGetVersion(3, 0, 0));
        Assert.Single(discovery.Plugins);
        Assert.False(Assert.Single(discovery.GetPluginDescriptors()).IsHostIncompatible);

        discovery.SavePluginEnabledStates([(incompatible.Id, false)]);
        discovery.Discover(workspace.CreateDirectory("empty-plugins"), new NuGetVersion(3, 0, 0));
        var missing = Assert.Single(discovery.GetPluginDescriptors());
        Assert.False(missing.IsAvailable);
        Assert.False(missing.IsHostIncompatible);
        Assert.False(missing.IsEnabled);

        discovery.Discover(root, new NuGetVersion(3, 0, 0));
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
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(),
            CreatePluginRepository());
        manager.Discover(root, new NuGetVersion(3, 0, 0));

        var descriptor = Assert.Single(manager.GetPluginDescriptors());
        Assert.Equal("test", descriptor.PrimaryExtension);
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
        var loggingAssemblyPath = typeof(ILogger).Assembly.Location;
        File.Copy(loggingAssemblyPath, Path.Combine(root, Path.GetFileName(loggingAssemblyPath)));
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(loggerFactory: factory),
            CreatePluginRepository());

        var discovery = manager.BuildDiscovery(root, new NuGetVersion(3, 0, 0));

        Assert.Contains(Assert.Single(discovery.Discovered).Capabilities,
            capability => capability.GetType().FullName == typeof(ConstructorLoggingCapability).FullName);
        Assert.Equal("SkyCD.Plugins.tests.runtime.assembly-plugin", provider.Category);
        Assert.Equal(new TestLogger<PluginManager>.LogEntry(LogLevel.Warning, "constructor warning at the configured minimum"),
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

public sealed class PluginDiscoveryCapabilityPlugin : IMenuPluginCapability, IFileReaderCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new("test", "Test", [".test"], ["application/x-test"], true, false);

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
    [
        new TestMenuItem("tests.command", "Tests", "Tools")
    ];


    public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

public sealed class StandaloneFileFormatCapability : IFileReaderCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new("standalone", "Standalone", [".stand"], ["application/x-standalone"], CanRead: true, CanWrite: false);

    public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

public sealed class ConstructorLoggingCapability : IPluginCapability
{
    public ConstructorLoggingCapability(ILogger logger)
    {
        if (logger.IsEnabled(LogLevel.Warning) && !logger.IsEnabled(LogLevel.Information))
        {
            logger.LogWarning("constructor warning at the configured {Setting}", "minimum");
        }

        logger.LogDebug("constructor debug");
    }
}

using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Extensions.Logging;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class PluginManagerLoadingTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    private string _root => workspace.Root;

    [Fact]
    public void LoadFromDirectories_LoadsPluginFromAssemblyWithoutManifest()
    {
        var pluginDir = Path.Combine(_root, "good");
        Directory.CreateDirectory(pluginDir);

        var assemblyName = Path.GetFileName(Assembly.GetExecutingAssembly().Location);
        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(pluginDir, assemblyName), overwrite: true);

        var logger = new TestLogger<PluginManager>();
        var assembliesLogger = new TestLogger<AssembliesListFactory>();
        var pluginManager = new PluginManager(logger, new AssembliesListFactory(assembliesLogger, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());
        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));

        Assert.Contains(pluginManager.Plugins, plugin => plugin.Id == "tests.runtime.assembly-plugin");
        Assert.Single(pluginManager.GetCapabilities<ILiveSourceCapability>());
        Assert.NotEmpty(pluginManager.GetCapabilities<IFileReaderCapability>());
        var metadataCapabilities = pluginManager.GetCapabilities<IMetadataGathererCapability>();
        Assert.Contains(metadataCapabilities, capability => capability is FakeMediaCapability);
        Assert.Contains(metadataCapabilities, capability => capability is ProbeAcceptingMetadataCapability);
        Assert.Contains(metadataCapabilities, capability => capability is ProbeRejectingMetadataCapability);
        Assert.Single(metadataCapabilities.OfType<FakePreviewCapability>());
        Assert.DoesNotContain(assembliesLogger.Entries, entry => entry.LogLevel >= LogLevel.Error);

        pluginManager.SavePluginEnabledStates([("tests.runtime.assembly-plugin", false)]);
        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));

        Assert.Empty(pluginManager.GetCapabilities<ILiveSourceCapability>());
        Assert.Empty(pluginManager.GetCapabilities<IFileReaderCapability>());
        Assert.Empty(pluginManager.GetCapabilities<IMetadataGathererCapability>());

        pluginManager.SavePluginEnabledStates([("tests.runtime.assembly-plugin", true)]);
        pluginManager.Discover(_root, new NuGetVersion(4, 0, 0));
        Assert.Empty(pluginManager.GetCapabilities<IMetadataGathererCapability>());
    }

    [Fact]
    public void Rediscovery_PreservesDisabledPreferenceAfterTemporaryUnavailability()
    {
        const string pluginId = "tests.runtime.assembly-plugin";
        var pluginPath = workspace.CreateDirectory("plugins");
        var missingPath = workspace.CreateDirectory("empty");
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(pluginPath, Path.GetFileName(assemblyPath)));
        var manager = CreateManager();
        var hostVersion = new NuGetVersion(3, 0, 0);

        manager.Discover(pluginPath, hostVersion);
        Assert.True(Assert.Single(manager.GetPluginDescriptors()).IsEnabled);
        Assert.Single(manager.GetCapabilities<ILiveSourceCapability>());
        manager.SavePluginEnabledStates([(pluginId, false)]);
        manager.Discover(pluginPath, hostVersion);
        var disabled = Assert.Single(manager.GetPluginDescriptors());
        Assert.False(disabled.IsEnabled);
        Assert.True(disabled.IsAvailable);
        Assert.Empty(manager.GetCapabilities<ILiveSourceCapability>());

        manager.Discover(missingPath, hostVersion);
        var unavailable = Assert.Single(manager.GetPluginDescriptors());
        Assert.False(unavailable.IsEnabled);
        Assert.False(unavailable.IsAvailable);

        manager.Discover(pluginPath, hostVersion);
        var rediscovered = Assert.Single(manager.GetPluginDescriptors());
        Assert.False(rediscovered.IsEnabled);
        Assert.True(rediscovered.IsAvailable);
        Assert.Empty(manager.GetCapabilities<ILiveSourceCapability>());

        manager.SavePluginEnabledStates([(pluginId, true)]);
        manager.Discover(pluginPath, hostVersion);
        Assert.Single(manager.GetCapabilities<ILiveSourceCapability>());
    }

    [Fact]
    public void FirstDiscovery_UsesTheExplicitPreferenceSavedBeforeThePluginAppears()
    {
        const string pluginId = "tests.runtime.assembly-plugin";
        var pluginPath = workspace.CreateDirectory("plugins");
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(pluginPath, Path.GetFileName(assemblyPath)));
        var manager = CreateManager();

        manager.SavePluginEnabledStates([(pluginId, false)]);
        manager.Discover(pluginPath, new NuGetVersion(3, 0, 0));

        var descriptor = Assert.Single(manager.GetPluginDescriptors());
        Assert.False(descriptor.IsEnabled);
        Assert.True(descriptor.IsAvailable);
        Assert.Empty(manager.GetCapabilities<ILiveSourceCapability>());
    }

    [Fact]
    public void LoadFromDirectories_ReportsDiagnosticWhenAssemblyLoadFails()
    {
        var pluginDir = Path.Combine(_root, "invalid");
        Directory.CreateDirectory(pluginDir);
        File.WriteAllText(Path.Combine(pluginDir, "broken.dll"), "this is not a valid .NET assembly");

        var logger = new TestLogger<PluginManager>();
        var assembliesLogger = new TestLogger<AssembliesListFactory>();
        var pluginManager = new PluginManager(logger, new AssembliesListFactory(assembliesLogger, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());
        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));

        Assert.Empty(pluginManager.Plugins);
        Assert.Contains(assembliesLogger.Entries, entry =>
            entry.LogLevel == LogLevel.Warning &&
            entry.Message.Contains("Skipped", StringComparison.OrdinalIgnoreCase) &&
            entry.Message.Contains("broken.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Discover_WithACancelledToken_LeavesTheDiscoveredSetUnchanged()
    {
        var pluginDir = Path.Combine(_root, "good");
        Directory.CreateDirectory(pluginDir);
        var assemblyName = Path.GetFileName(Assembly.GetExecutingAssembly().Location);
        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(pluginDir, assemblyName), overwrite: true);

        var logger = new TestLogger<PluginManager>();
        var pluginManager = new PluginManager(logger, new AssembliesListFactory(new TestLogger<AssembliesListFactory>(), PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());
        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));
        var discoveredBefore = pluginManager.AvailablePlugins.ToArray();
        Assert.NotEmpty(discoveredBefore);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            pluginManager.Discover(pluginDir, new NuGetVersion(3, 0, 0), cancellation.Token));
        Assert.Equal(discoveredBefore, pluginManager.AvailablePlugins);
    }

    [Fact]
    public void LoadFromDirectories_ReportsDiagnosticWhenDirectoryDoesNotExist()
    {
        var missingDirectory = Path.Combine(_root, "missing");
        var logger = new TestLogger<PluginManager>();
        var assembliesLogger = new TestLogger<AssembliesListFactory>();
        var pluginManager = new PluginManager(logger, new AssembliesListFactory(assembliesLogger, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());

        pluginManager.Discover(missingDirectory, new NuGetVersion(3, 0, 0));

        Assert.Empty(pluginManager.Plugins);
        Assert.Contains(assembliesLogger.Entries, entry =>
            entry.LogLevel == LogLevel.Warning &&
            entry.Message.Contains("Plugin directory not found", StringComparison.OrdinalIgnoreCase) &&
            entry.Message.Contains(missingDirectory, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LoadFromDirectories_IgnoresObjAndReferenceOutputs_AndDeduplicatesAssemblyName()
    {
        var pluginA = Path.Combine(_root, "a");
        var pluginB = Path.Combine(_root, "b");
        var objOutput = Path.Combine(pluginA, "obj", "Release", "net10.0");
        var binOutput = Path.Combine(pluginB, "bin", "Release", "net10.0");
        Directory.CreateDirectory(objOutput);
        Directory.CreateDirectory(binOutput);

        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        var assemblyName = Path.GetFileName(assemblyPath);
        File.Copy(assemblyPath, Path.Combine(objOutput, assemblyName), overwrite: true);
        File.Copy(assemblyPath, Path.Combine(binOutput, assemblyName), overwrite: true);
        File.WriteAllText(Path.Combine(pluginB, "b.csproj"), "<Project />");

        var logger = new TestLogger<PluginManager>();
        var assembliesLogger = new TestLogger<AssembliesListFactory>();
        var pluginManager = new PluginManager(logger, new AssembliesListFactory(assembliesLogger, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());
        var combinedPaths = string.Join(Path.PathSeparator, pluginA, pluginB);

        pluginManager.Discover(combinedPaths, new NuGetVersion(3, 0, 0));

        Assert.Contains(pluginManager.Plugins, plugin => plugin.Id == "tests.runtime.assembly-plugin");
        Assert.DoesNotContain(
            assembliesLogger.Entries,
            entry => entry.LogLevel == LogLevel.Warning &&
                     entry.Message.Contains("already loaded", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadFromConfiguredRoot_AcceptsDeployedPluginsAtOrBelowBin(bool useBinAsRoot)
    {
        var bin = Path.Combine(_root, "portable", "bin");
        var pluginRoot = useBinAsRoot ? bin : Path.Combine(bin, "Plugins");
        Directory.CreateDirectory(pluginRoot);
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(pluginRoot, Path.GetFileName(assemblyPath)));
        var brokenPath = Path.Combine(pluginRoot, "broken.dll");
        File.WriteAllText(brokenPath, "invalid .NET assembly");

        var logger = new TestLogger<AssembliesListFactory>();
        var factory = new AssembliesListFactory(logger, PluginRuntimeProfile.Options);

        var assembly = Assert.Single(factory.BuildFromPaths([pluginRoot]));

        Assert.Equal(Assembly.GetExecutingAssembly(), assembly);
        Assert.Contains(logger.Entries, entry => entry.LogLevel == LogLevel.Warning &&
            entry.Message.Contains(brokenPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LoadFromDirectories_SkipsBuildOutputWhoseProjectIsGone()
    {
        var binOutput = Path.Combine(_root, "deleted", "bin", "Release", "net10.0");
        Directory.CreateDirectory(binOutput);
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(binOutput, Path.GetFileName(assemblyPath)), overwrite: true);

        var pluginManager = CreateManager();

        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));

        Assert.Empty(pluginManager.Plugins);
    }

    [Fact]
    public void LoadFromDirectories_LoadsBuildOutputBesideItsProject()
    {
        var project = Path.Combine(_root, "project");
        var binOutput = Path.Combine(project, "bin", "Release", "net10.0");
        Directory.CreateDirectory(binOutput);
        File.WriteAllText(Path.Combine(project, "project.csproj"), "<Project />");
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        File.Copy(assemblyPath, Path.Combine(binOutput, Path.GetFileName(assemblyPath)), overwrite: true);

        var pluginManager = CreateManager();

        pluginManager.Discover(_root, new NuGetVersion(3, 0, 0));

        Assert.Contains(pluginManager.Plugins, plugin => plugin.Id == "tests.runtime.assembly-plugin");
    }

    public void Dispose()
    {
        workspace.Dispose();
    }

    private PluginManager CreateManager() =>
        new(new TestLogger<PluginManager>(),
            new AssembliesListFactory(new TestLogger<AssembliesListFactory>(), PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), CreatePluginRepository());

    private IRepository<PluginDocument> CreatePluginRepository()
    {
        var databaseManager = new DatabaseManager();
        var directory = workspace.CreateDirectory(Path.Combine("plugin-runtime-loading-db",
            Guid.NewGuid().ToString("N")));
        databaseManager.Connect("default", directory);
        var repositoryManager = new RepositoryManager(databaseManager);
        return (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>();
    }
}

internal sealed class TestLogger<T> : ILogger<T>
{
    public List<LogEntry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
    }

    public sealed record LogEntry(LogLevel LogLevel, string Message);
}

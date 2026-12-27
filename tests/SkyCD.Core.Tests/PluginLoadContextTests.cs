using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Couchbase.Lite;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Loading;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Core.Tests;

/// <summary>
/// Issue #1229: plugins load in per-folder collectible contexts instead of the default context.
/// </summary>
public sealed class PluginLoadContextTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    private string root => workspace.Root;

    public void Dispose()
    {
        // Windows keeps a loaded assembly file locked until the collectible context finishes
        // unloading, so nudge the collector before the workspace deletes the tree. Linux and macOS
        // delete the file immediately.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        workspace.Dispose();
    }

    [Fact]
    public void SideBySideConflictingVersions_LoadInSeparateContexts()
    {
        var firstDir = Path.Combine(root, "first");
        var secondDir = Path.Combine(root, "second");
        Directory.CreateDirectory(firstDir);
        Directory.CreateDirectory(secondDir);

        var packageDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget", "packages", "system.reflection.metadataloadcontext", "10.0.15", "lib");
        var firstSource = Path.Combine(packageDir, "netstandard2.0", "System.Reflection.MetadataLoadContext.dll");
        var secondSource = Path.Combine(packageDir, "net10.0", "System.Reflection.MetadataLoadContext.dll");
        Assert.True(File.Exists(firstSource), "Old-target fixture assembly must exist in the NuGet cache.");
        Assert.True(File.Exists(secondSource), "New-target fixture assembly must exist in the NuGet cache.");

        var firstPath = Path.Combine(firstDir, "Conflict.dll");
        var secondPath = Path.Combine(secondDir, "Conflict.dll");
        File.Copy(firstSource, firstPath);
        File.Copy(secondSource, secondPath);

        PluginLoadContext firstContext = new(firstDir, PluginRuntimeProfile.SharedHostAssemblies);
        PluginLoadContext secondContext = new(secondDir, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            var first = firstContext.LoadEntry(firstPath);
            var second = secondContext.LoadEntry(secondPath);

            Assert.NotSame(first, second);
            Assert.Equal(first.GetName().Name, second.GetName().Name);
            Assert.NotEqual(first.ManifestModule.ModuleVersionId, second.ManifestModule.ModuleVersionId);
            Assert.Same(firstContext, AssemblyLoadContext.GetLoadContext(first));
            Assert.Same(secondContext, AssemblyLoadContext.GetLoadContext(second));
            Assert.Equal(firstPath, first.Location);
            Assert.Equal(secondPath, second.Location);
        }
        finally
        {
            firstContext.Unload();
            secondContext.Unload();
        }
    }

    [Theory]
    [InlineData(".backup-")]
    [InlineData(".REPLACE-")]
    [InlineData(".uninstall-")]
    public void Discovery_IgnoresMarketplaceWorkingFolders(string prefix)
    {
        const string assemblyFile = "SkyCD.Plugin.SlipSlice.dll";
        var workingDirectory = workspace.CreateDirectory(Path.Combine("configured", prefix + "test-123", "lib", "net10.0"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Slice.dll"), Path.Combine(workingDirectory, assemblyFile));
        File.WriteAllText(Path.Combine(workingDirectory, "broken.dll"), "not a CLR assembly");

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        Assert.Empty(factory.BuildFromPaths([root]));
        Assert.Empty(factory.LoadedContexts);
        Assert.Empty(PluginEntryScanner.FindUnreadableAssemblyPaths(root, PluginRuntimeProfile.Options));
    }

    [Fact]
    public void Discovery_LoadsDistinctPluginsWithTheSameAssemblyIdentityFromOneRoot()
    {
        const string assemblyFile = "SkyCD.Plugin.SlipSlice.dll";
        var firstDir = workspace.CreateDirectory("first");
        var secondDir = workspace.CreateDirectory("second");
        var duplicateDir = workspace.CreateDirectory("third");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Slice.dll"), Path.Combine(firstDir, assemblyFile));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "IdentityTwin.dll"), Path.Combine(secondDir, assemblyFile));
        File.Copy(Path.Combine(firstDir, assemblyFile), Path.Combine(duplicateDir, assemblyFile));

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var manager = new PluginManager(NullLogger<PluginManager>.Instance, factory,
            new DiscoveredPluginFactory(), CreatePluginRepository());
        var discovery = manager.BuildDiscovery(root, new NuGetVersion(3, 0, 0));
        try
        {
            Assert.Equal(2, discovery.Discovered.Count);
            var first = Assert.Single(discovery.Discovered, plugin => plugin.Id == "skycd.plugin.slip-slice");
            var second = Assert.Single(discovery.Discovered, plugin => plugin.Id == "tests.runtime.identity-twin");
            var firstAssembly = Assert.Single(first.Capabilities).GetType().Assembly;
            var secondAssembly = Assert.Single(second.Capabilities).GetType().Assembly;

            Assert.Equal(firstAssembly.FullName, secondAssembly.FullName);
            Assert.NotEqual(firstAssembly.ManifestModule.ModuleVersionId, secondAssembly.ManifestModule.ModuleVersionId);
            var firstContext = Assert.IsType<PluginLoadContext>(AssemblyLoadContext.GetLoadContext(firstAssembly));
            var secondContext = Assert.IsType<PluginLoadContext>(AssemblyLoadContext.GetLoadContext(secondAssembly));
            Assert.NotSame(firstContext, secondContext);
        }
        finally
        {
            foreach (var context in discovery.LoadedContexts)
            {
                context.Unload();
            }
        }
    }

    [Theory]
    [InlineData(typeof(LocalizationService))]
    [InlineData(typeof(DatabaseManager))]
    [InlineData(typeof(Collection))]
    [InlineData(typeof(ITranslationService))]
    [InlineData(typeof(SkyCD.Runtime.Environments.Management.IRuntimeManager))]
    public void BundledSharedAssembly_UsesHostAssembly(Type sharedType)
    {
        var pluginDir = workspace.CreateDirectory("shared-host");
        var entryAssembly = Assembly.GetExecutingAssembly().Location;
        var entryPath = Path.Combine(pluginDir, Path.GetFileName(entryAssembly));
        File.Copy(entryAssembly, entryPath);
        File.Copy(Path.ChangeExtension(entryAssembly, ".deps.json"), Path.ChangeExtension(entryPath, ".deps.json"));

        var hostAssembly = sharedType.Assembly;
        var bundledPath = Path.Combine(pluginDir, Path.GetFileName(hostAssembly.Location));
        File.Copy(hostAssembly.Location, bundledPath);
        var resolvedPath = new AssemblyDependencyResolver(entryPath).ResolveAssemblyToPath(hostAssembly.GetName());
        // macOS can resolve the temporary directory through /private/var rather than /var.
        Assert.EndsWith(Path.Combine(Path.GetFileName(pluginDir), Path.GetFileName(bundledPath)), resolvedPath,
            StringComparison.Ordinal);

        var context = new PluginLoadContext(pluginDir, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            context.LoadEntry(entryPath);

            Assert.Same(hostAssembly, context.LoadFromAssemblyName(hostAssembly.GetName()));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void RediscoveryDoesNotUnloadContextsStillUsedByAnOperation()
    {
        var pluginDir = workspace.CreateDirectory("retained");
        var entryPath = Path.Combine(pluginDir, "SkyCD.Plugin.SlipSlice.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Slice.dll"), entryPath);
        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var manager = new PluginManager(NullLogger<PluginManager>.Instance, factory,
            new DiscoveredPluginFactory(), CreatePluginRepository());
        var entry = DiscoverEntry();
        manager.Discover(workspace.CreateDirectory("empty"), new NuGetVersion(3, 0, 0));
        Assert.Empty(manager.AvailablePlugins);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var context = Assert.IsType<PluginLoadContext>(AssemblyLoadContext.GetLoadContext(entry));
        Assert.Same(entry, context.LoadEntry(entryPath));

        [MethodImpl(MethodImplOptions.NoInlining)]
        Assembly DiscoverEntry()
        {
            manager.Discover(pluginDir, new NuGetVersion(3, 0, 0));
            return Assert.Single(Assert.Single(manager.AvailablePlugins).Capabilities).GetType().Assembly;
        }
    }

    [Fact]
    public void UnloadedContext_RejectsFurtherLoads()
    {
        var pluginDir = Path.Combine(root, "unload");
        Directory.CreateDirectory(pluginDir);
        var entryPath = Path.Combine(pluginDir, "Entry.dll");
        File.Copy(Assembly.GetExecutingAssembly().Location, entryPath, overwrite: true);

        var context = new PluginLoadContext(pluginDir, PluginRuntimeProfile.SharedHostAssemblies);
        try
        {
            Assert.NotNull(context.LoadEntry(entryPath));
        }
        finally
        {
            context.Unload();
        }

        Assert.Throws<InvalidOperationException>(() => context.LoadEntry(entryPath));
    }

    [Fact]
    public void NestedStrayDll_IsNeverLoaded()
    {
        var pluginDir = Path.Combine(root, "stray");
        var nested = Path.Combine(pluginDir, "sub", "deep");
        Directory.CreateDirectory(nested);

        var entryPath = Path.Combine(pluginDir, "Entry.dll");
        File.Copy(Assembly.GetExecutingAssembly().Location, entryPath, overwrite: true);
        var strayPath = Path.Combine(nested, "Stray.dll");
        File.Copy(typeof(DiscoveredPluginFactory).Assembly.Location, strayPath, overwrite: true);

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var assemblies = factory.BuildFromPaths([pluginDir]);
        try
        {
            Assert.Contains(assemblies, assembly =>
                string.Equals(assembly.Location, entryPath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(assemblies, assembly =>
                string.Equals(assembly.Location, strayPath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly =>
                string.Equals(assembly.Location, strayPath, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            foreach (var context in factory.LoadedContexts)
            {
                context.Unload();
            }
        }
    }

    [Fact]
    public void Discovery_DoesNotPolluteDefaultContext()
    {
        var pluginDir = Path.Combine(root, "clean");
        Directory.CreateDirectory(pluginDir);
        var entryPath = Path.Combine(pluginDir, Path.GetFileName(Assembly.GetExecutingAssembly().Location));
        File.Copy(Assembly.GetExecutingAssembly().Location, entryPath, overwrite: true);

        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(),
            CreatePluginRepository());

        manager.Discover(pluginDir, new NuGetVersion(3, 0, 0));

        Assert.Contains(manager.Plugins, plugin => plugin.Id == "tests.runtime.assembly-plugin");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        // AppDomain.GetAssemblies includes every load context. Pollution is a second copy in the
        // default context, whose location is the file copied under the test root.
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, assembly =>
            !string.IsNullOrWhiteSpace(assembly.Location) &&
            assembly.Location.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        Assert.Single(AppDomain.CurrentDomain.GetAssemblies(), assembly =>
            string.Equals(assembly.GetName().Name, "SkyCD.SDK", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SharedSdk_NeverLoadsSecondCopy()
    {
        var pluginDir = Path.Combine(root, "shared");
        Directory.CreateDirectory(pluginDir);
        File.Copy(Assembly.GetExecutingAssembly().Location,
            Path.Combine(pluginDir, Path.GetFileName(Assembly.GetExecutingAssembly().Location)), overwrite: true);

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var assemblies = factory.BuildFromPaths([pluginDir]);
        try
        {
            Assert.NotEmpty(assemblies);
            Assert.DoesNotContain(assemblies, assembly =>
                string.Equals(assembly.GetName().Name, "SkyCD.SDK", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            foreach (var context in factory.LoadedContexts)
            {
                context.Unload();
            }
        }
    }

    [Theory]
    [InlineData("Microsoft.Extensions.Logging.Abstractions")]
    [InlineData("SkyCD.UI")]
    [InlineData("SkyCD.UI.Components")]
    [InlineData("SkyCD.UI.Localization")]
    [InlineData("IconPacks.Avalonia")]
    [InlineData("IconPacks.Avalonia.Core")]
    [InlineData("IconPacks.Avalonia.Lucide")]
    // Mapsui draws through the host renderer's Avalonia.Skia lease, which a second copy would shadow.
    [InlineData("Avalonia.Skia")]
    [InlineData("SkiaSharp")]
    [InlineData("HarfBuzzSharp")]
    public void HostContractAndRenderingAssemblies_AreSharedWithTheHost(string assemblyName) =>
        Assert.True(PluginLoadContext.IsSharedHostAssembly(assemblyName, PluginRuntimeProfile.SharedHostAssemblies));

    private IRepository<PluginDocument> CreatePluginRepository()
    {
        var databaseManager = new DatabaseManager();
        var directory = workspace.CreateDirectory(Path.Combine("plugin-load-context-db",
            Guid.NewGuid().ToString("N")));
        databaseManager.Connect("default", directory);
        var repositoryManager = new RepositoryManager(databaseManager);
        return (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>();
    }
}

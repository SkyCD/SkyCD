using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

/// <summary>
/// Issue #2505: providers installed, updated and removed while a consumer is active, and the collectible
/// contexts stay unloadable after the host hands a capability across plugin boundaries.
/// </summary>
public sealed class PluginProvisioningLoadingTests : IDisposable
{
    private const string ProviderId = "tests.runtime.provisioning-provider";
    private const string ConsumerId = "tests.runtime.provisioning-consumer";
    private static readonly Version HostVersion = new(3, 0, 0);

    private readonly TestWorkspace workspace = new();

    public void Dispose()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        workspace.Dispose();
    }

    [Fact]
    public void DeclaredDependency_ResolvesInstalledAssemblyByPluginId()
    {
        var consumerRoot = workspace.CreateDirectory("dependent");
        var providerRoot = workspace.CreateDirectory("dependency");
        CopyPlugin(consumerRoot, "consumer", "ProvisioningConsumer.dll");
        CopyPlugin(providerRoot, "provider", "ProvisioningProvider.dll");

        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        var assemblies = factory.BuildFromPaths([consumerRoot, providerRoot]);
        var consumer = Assert.Single(assemblies,
            assembly => assembly.GetName().Name == "SkyCD.Plugin.ProvisioningConsumer");
        var provider = Assert.Single(assemblies,
            assembly => assembly.GetName().Name == "SkyCD.Plugin.ProvisioningProvider");

        var consumerContext = AssemblyLoadContext.GetLoadContext(consumer)!;
        var providerContext = AssemblyLoadContext.GetLoadContext(provider)!;
        Assert.NotSame(consumerContext, providerContext);
        Assert.Same(provider, consumerContext.LoadFromAssemblyName(provider.GetName()));
        Assert.Throws<FileNotFoundException>(() => providerContext.LoadFromAssemblyName(consumer.GetName()));
    }

    [Fact]
    public void InstalledProvider_IsInjectedReinjectedAndDroppedAtRuntime()
    {
        var root = workspace.CreateDirectory("plugins");
        CopyPlugin(root, "provider", "ProvisioningProvider.dll");
        CopyPlugin(root, "consumer", "ProvisioningConsumer.dll");
        var manager = CreateManager();
        manager.SavePluginEnabledStates([(ConsumerId, true)]);

        manager.Discover(root, HostVersion);
        DisposeAll(Handoff(manager));
        var firstConsumerCapability = Assert.Single(Consumer(manager).Capabilities);
        var firstProviderCapability = Assert.Single(Provider(manager).Capabilities);
        Assert.Same(firstProviderCapability, Injected(firstConsumerCapability));
        Assert.Equal(1, Initializations(firstConsumerCapability));

        // Every discovery pass rebuilds the collectible assemblies and wires the fresh consumer.
        manager.Discover(root, HostVersion);
        DisposeAll(Handoff(manager));
        var secondConsumerCapability = Assert.Single(Consumer(manager).Capabilities);
        var secondProviderCapability = Assert.Single(Provider(manager).Capabilities);
        Assert.NotSame(firstConsumerCapability, secondConsumerCapability);
        Assert.Same(secondProviderCapability, Injected(secondConsumerCapability));

        // Disabling the provider deactivates the consumer, which keeps the object it was given.
        manager.SavePluginEnabledStates([(ProviderId, false)]);
        manager.Discover(root, HostVersion);
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == ConsumerId);
        Assert.Same(secondProviderCapability, Injected(secondConsumerCapability));

        // Removing the provider keeps the consumer installed but inactive. Windows keeps the loaded
        // provider assembly locked, so the removal is simulated by discovering a root without it.
        var withoutProvider = workspace.CreateDirectory("consumer-only");
        CopyPlugin(withoutProvider, "consumer", "ProvisioningConsumer.dll");
        manager.SavePluginEnabledStates([(ProviderId, true)]);
        manager.Discover(withoutProvider, HostVersion);
        Assert.DoesNotContain(manager.Plugins, plugin => plugin.Id == ConsumerId);
        Assert.Contains(manager.AvailablePlugins, plugin => plugin.Id == ConsumerId);
    }

    [Fact]
    public void InjectedCapability_DoesNotKeepTheConsumerContextFromUnloading()
    {
        var root = workspace.CreateDirectory("unload");
        CopyPlugin(root, "provider", "ProvisioningProvider.dll");
        CopyPlugin(root, "consumer", "ProvisioningConsumer.dll");
        var manager = CreateManager();
        manager.SavePluginEnabledStates([(ConsumerId, true)]);

        var (consumerAssembly, context) = DiscoverConsumer();
        Assert.True(consumerAssembly.IsAlive);

        manager.Discover(workspace.CreateDirectory("empty"), HostVersion);
        context.Unload();
        for (var attempt = 0; attempt < 10 && consumerAssembly.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(consumerAssembly.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        (WeakReference Assembly, AssemblyLoadContext Context) DiscoverConsumer()
        {
            manager.Discover(root, HostVersion);
            var containers = Handoff(manager);
            var consumerCapability = Assert.Single(Consumer(manager).Capabilities);
            Assert.Same(Assert.Single(Provider(manager).Capabilities), Injected(consumerCapability));
            var assembly = consumerCapability.GetType().Assembly;
            var context = AssemblyLoadContext.GetLoadContext(assembly)!;
            DisposeAll(containers);
            return (new WeakReference(assembly), context);
        }
    }

    private PluginManager CreateManager()
    {
        var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.CreateDirectory(Path.Combine("provisioning-db",
            Guid.NewGuid().ToString("N"))));
        var repositoryManager = new RepositoryManager(databaseManager);
        return new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(),
            (IRepository<PluginDocument>)repositoryManager.For<PluginDocument>());
    }

    private static DiscoveredPlugin Consumer(PluginManager manager) =>
        manager.Plugins.Single(plugin => plugin.Id == ConsumerId);

    private static DiscoveredPlugin Provider(PluginManager manager) =>
        manager.Plugins.Single(plugin => plugin.Id == ProviderId);

    private static object? Injected(IPluginCapability capability) =>
        capability.GetType().GetProperty("Injected")!.GetValue(capability);

    private static int Initializations(IPluginCapability capability) =>
        (int)capability.GetType().GetProperty("Initializations")!.GetValue(capability)!;

    private static IReadOnlyList<IContainer> Handoff(PluginManager manager) =>
        PluginServiceRegistrator.InitializeRequiredPluginConsumers(manager.Plugins.ToList());

    private static void DisposeAll(IReadOnlyList<IContainer> containers)
    {
        foreach (var container in containers)
        {
            container.Dispose();
        }
    }

    private static string CopyPlugin(string root, string folder, string source)
    {
        var target = Directory.CreateDirectory(Path.Combine(root, folder));
        File.Copy(Path.Combine(AppContext.BaseDirectory, source),
            Path.Combine(target.FullName, Path.GetFileName(source)), overwrite: true);
        return target.FullName;
    }
}

using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Host.SettingsFixture;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class DialogPluginDiscoveryTests
{
    [Fact]
    public void FolderDiscoveryFindsPluginWithServiceConstructor()
    {
        using var workspace = new TestWorkspace();
        var assemblyPath = typeof(FixtureConfigurationCapability).Assembly.Location;
        File.Copy(assemblyPath, workspace.GetPath(Path.GetFileName(assemblyPath)));

        var assemblies = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options)
            .BuildFromPaths([workspace.Root]);
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assert.Single(assemblies));

        Assert.Contains(plugin.Capabilities,
            capability => capability.GetType().FullName == typeof(FixtureConfigurationCapability).FullName);
    }
}

using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Feature.Locations;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class DialogPluginDiscoveryTests
{
    [Fact]
    public void FolderDiscoveryFindsPluginWithDialogConstructor()
    {
        using var workspace = new TestWorkspace();
        var assemblyPath = typeof(LocationsPlugin).Assembly.Location;
        File.Copy(assemblyPath, workspace.GetPath(Path.GetFileName(assemblyPath)));

        var assemblies = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance)
            .BuildFromPaths([workspace.Root]);
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assert.Single(assemblies));

        Assert.Contains(plugin.Capabilities,
            capability => capability.GetType().FullName == typeof(LocationsPlugin).FullName);
    }
}

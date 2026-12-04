using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class PluginPathDiscoveryTests
{
    [Fact]
    public void LocalBuild_DiscoversPluginOutputsBeyondTheAppSourceFolder()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(workspace.GetPath("SkyCD.slnx"), "<Solution />");
        var appSourcePlugins = workspace.CreateDirectory(Path.Combine("src", "SkyCD.App", "Plugins"));
        File.WriteAllText(Path.Combine(appSourcePlugins, "PluginRuntimeSynchronizer.cs"), "// App source");
        var buildDirectory = workspace.CreateDirectory(Path.Combine("src", "SkyCD.App", "bin", "Release", "net10.0"));
        const string pluginProject = "SkyCD.Plugin.FileFormat.Json";
        var project = workspace.CreateDirectory(Path.Combine("Plugins", pluginProject));
        File.WriteAllText(Path.Combine(project, pluginProject + ".csproj"), "<Project />");
        var output = workspace.CreateDirectory(Path.Combine("Plugins", pluginProject, "bin", "Release", "net10.0"));
        var sourcePlugins = CliHost.TryReadPluginPathFromAppSettings()!;
        var configuration = typeof(PluginPathDiscoveryTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var assembly = pluginProject + ".dll";
        File.Copy(Path.Combine(sourcePlugins, pluginProject, "bin", configuration, "net10.0", assembly),
            Path.Combine(output, assembly));

        var pluginPath = CliHost.ResolveInstalledPluginPath(buildDirectory);

        Assert.Equal(workspace.GetPath("Plugins"), pluginPath);
        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        var discoveredAssembly = Assert.Single(factory.BuildFromPaths([pluginPath!]));
        try
        {
            var plugin = new DiscoveredPluginFactory().BuildFromAssembly(discoveredAssembly);
            var formats = plugin.Capabilities.OfType<IFileFormatPluginCapability>()
                .Select(capability => capability.SupportedFormat).ToArray();
            Assert.Contains(formats, format => format.FormatId == "skycd-json" && format.CanRead);
            Assert.Contains(formats, format => format.FormatId == "skycd-json-export" && !format.CanRead && format.CanWrite);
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
    public void AdjacentDeploymentDirectory_TakesPrecedenceOverTheSolutionPlugins()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(workspace.GetPath("SkyCD.slnx"), "<Solution />");
        workspace.CreateDirectory("Plugins");
        var output = workspace.CreateDirectory(Path.Combine("src", "SkyCD.App", "bin", "Release", "net10.0"));
        var deployed = Directory.CreateDirectory(Path.Combine(output, "Plugins")).FullName;

        Assert.Equal(deployed, CliHost.ResolveInstalledPluginPath(output));
    }
}

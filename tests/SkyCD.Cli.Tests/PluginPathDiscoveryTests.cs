using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class PluginPathDiscoveryTests
{
    [Theory]
    [InlineData("SkyCD.Plugin.Sample.CatalogFixture", "advanced-skycd", true)]
#if MARKETPLACE_CONFORMANCE
    [InlineData("SkyCD.Plugin.FileFormat.LegacySkyCD", "legacy-scd-binary", false)]
    [InlineData("SkyCD.Plugin.FileFormat.CompressedTextSkyCD", "legacy-cscd", true)]
#endif
    public void LocalBuild_DiscoversPluginOutputsBeyondTheAppSourceFolder(
        string pluginProject, string formatId, bool canRead)
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(workspace.GetPath("SkyCD.slnx"), "<Solution />");
        var appSourcePlugins = workspace.CreateDirectory(Path.Combine("src", "SkyCD.App", "Plugins"));
        File.WriteAllText(Path.Combine(appSourcePlugins, "PluginRuntimeSynchronizer.cs"), "// App source");
        var buildDirectory = workspace.CreateDirectory(Path.Combine("src", "SkyCD.App", "bin", "Release", "net10.0"));
        var project = workspace.CreateDirectory(Path.Combine("Plugins", pluginProject));
        File.WriteAllText(Path.Combine(project, pluginProject + ".csproj"), "<Project />");
        var output = workspace.CreateDirectory(Path.Combine("Plugins", pluginProject, "bin", "Release", "net10.0"));
        var installedPlugins = Path.Combine(AppContext.BaseDirectory, "Plugins");
        var assembly = pluginProject + ".dll";
        File.Copy(Path.Combine(installedPlugins, pluginProject, assembly),
            Path.Combine(output, assembly));

        var pluginPath = CliHost.ResolveInstalledPluginPath(buildDirectory);

        Assert.Equal(workspace.GetPath("Plugins"), pluginPath);
        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var discoveredAssembly = Assert.Single(factory.BuildFromPaths([pluginPath!]));
        try
        {
            var plugin = new DiscoveredPluginFactory().BuildFromAssembly(discoveredAssembly);
            var formats = plugin.Capabilities.Select(capability => capability switch
                {
                    IFileReaderCapability reader => reader.SupportedFormat,
                    IFileWriterCapability writer => writer.SupportedFormat,
                    _ => null
                }).OfType<FileFormatDescriptor>().ToArray();
            Assert.Contains(formats, format => format.FormatId == formatId && format.CanRead == canRead && format.CanWrite);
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

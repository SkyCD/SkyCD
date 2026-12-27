using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class LegacyMarketplacePluginPathTests
{
    [Fact]
    public void DiscoveryPath_IncludesPluginInstalledInLegacyMarketplaceRoot()
    {
        using var workspace = new TestWorkspace();
        var installedPath = workspace.CreateDirectory("InstalledPlugins");
        var legacyRoot = workspace.CreateDirectory(Path.Combine("state", "plugins"));
        const string pluginProject = "SkyCD.Plugin.Sample.CatalogFixture";
        var legacyPlugin = workspace.CreateDirectory(Path.Combine("state", "plugins", pluginProject));
        var installedPlugins = Path.Combine(AppContext.BaseDirectory, "Plugins");
        var assembly = pluginProject + ".dll";
        File.Copy(Path.Combine(installedPlugins, pluginProject, assembly),
            Path.Combine(legacyPlugin, assembly));

        var discoveryPath = PluginRootResolver.AppendLegacyMarketplaceRoot(installedPath, legacyRoot);

        Assert.Equal(string.Join(Path.PathSeparator, installedPath, legacyRoot), discoveryPath);
        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options);
        var discoveredAssembly = Assert.Single(factory.BuildFromPaths(
            discoveryPath.Split(Path.PathSeparator, System.StringSplitOptions.RemoveEmptyEntries)));
        try
        {
            var plugin = new DiscoveredPluginFactory().BuildFromAssembly(discoveredAssembly);
            var formats = plugin.Capabilities.Select(capability => capability switch
                {
                    IFileReaderCapability reader => reader.SupportedFormat,
                    IFileWriterCapability writer => writer.SupportedFormat,
                    _ => null
                }).OfType<FileFormatDescriptor>().ToArray();
            Assert.Contains(formats, format => format.FormatId == "advanced-skycd" && format.CanRead && format.CanWrite);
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
    public void DiscoveryPath_DoesNotAppendMissingLegacyRoot()
    {
        using var workspace = new TestWorkspace();
        var installedPath = workspace.CreateDirectory("InstalledPlugins");

        Assert.Equal(installedPath,
            PluginRootResolver.AppendLegacyMarketplaceRoot(installedPath, workspace.GetPath("MissingMarketplacePlugins")));
    }

    [Fact]
    public void DiscoveryPath_DeduplicatesConfiguredAndLegacyRoots()
    {
        using var workspace = new TestWorkspace();
        var installedPath = workspace.CreateDirectory("InstalledPlugins");
        var legacyRoot = workspace.CreateDirectory(Path.Combine("state", "plugins"));

        var discoveryPath = PluginRootResolver.AppendLegacyMarketplaceRoot(
            string.Join(Path.PathSeparator, installedPath, legacyRoot, Path.Combine(installedPath, ".")),
            legacyRoot);

        Assert.Equal(string.Join(Path.PathSeparator, installedPath, legacyRoot), discoveryPath);
    }
}

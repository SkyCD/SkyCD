using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.FileFormats;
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
        const string pluginProject = "SkyCD.Plugin.FileFormat.Json";
        var legacyPlugin = workspace.CreateDirectory(Path.Combine("state", "plugins", pluginProject));
        var sourcePlugins = CliHost.TryReadPluginPathFromAppSettings()!;
        var configuration = typeof(LegacyMarketplacePluginPathTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var assembly = pluginProject + ".dll";
        File.Copy(Path.Combine(sourcePlugins, pluginProject, "bin", configuration, "net10.0", assembly),
            Path.Combine(legacyPlugin, assembly));

        var discoveryPath = CliHost.IncludeLegacyMarketplaceFolder(installedPath, legacyRoot);

        Assert.Equal(string.Join(Path.PathSeparator, installedPath, legacyRoot), discoveryPath);
        var factory = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        var discoveredAssembly = Assert.Single(factory.BuildFromPaths(
            discoveryPath.Split(Path.PathSeparator, System.StringSplitOptions.RemoveEmptyEntries)));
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
    public void DiscoveryPath_DoesNotAppendMissingLegacyRoot()
    {
        using var workspace = new TestWorkspace();
        var installedPath = workspace.CreateDirectory("InstalledPlugins");

        Assert.Equal(installedPath,
            CliHost.IncludeLegacyMarketplaceFolder(installedPath, workspace.GetPath("MissingMarketplacePlugins")));
    }
}

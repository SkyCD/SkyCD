using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class ServiceRegistratorTests
{
    [Fact]
    public void PluginCapabilityServiceRegistrator_RegistersPluginCapabilities()
    {
        using var workspace = new TestWorkspace();
        var plugin = new DiscoveredPlugin
        {
            Id = "tests.runtime.di",
            Name = "Runtime Di",
            Version = new Version(1, 2, 3),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "tests.runtime.di.dll",
            Capabilities =
            [
                new StandaloneFileFormatCapability()
            ]
        };

        using var provider = new DryIoc.Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(provider);
        var databasePath = workspace.CreateDirectory(Path.Combine("skycd-runtime-registrator-tests",
            Guid.NewGuid().ToString("N")));
        provider.RegisterDelegate<DatabaseManager>(_ =>
        {
            var manager = new DatabaseManager();
            manager.Connect("default", databasePath);
            return manager;
        }, Reuse.Singleton);
        provider.RegisterDelegate<RepositoryManager>(resolver => new RepositoryManager(resolver.Resolve<DatabaseManager>()), Reuse.Singleton);

        var pluginById = new Dictionary<string, DiscoveredPlugin>(StringComparer.OrdinalIgnoreCase)
        {
            [plugin.Id] = plugin
        };

        provider.RegisterInstance<IReadOnlyList<DiscoveredPlugin>>([plugin]);
        provider.RegisterInstance<IReadOnlyCollection<DiscoveredPlugin>>([plugin]);
        provider.RegisterInstance<IReadOnlyDictionary<string, DiscoveredPlugin>>(pluginById);
        PluginServiceRegistrator.RegisterCapabilities(provider, plugin);

        var discovered = provider.Resolve<IReadOnlyList<DiscoveredPlugin>>();
        var byId = provider.Resolve<IReadOnlyDictionary<string, DiscoveredPlugin>>();
        var formatCapabilities = provider.ResolveMany<IFileReaderCapability>().ToList();
        var keyedFormatCapability =
            provider.Resolve<IFileReaderCapability>(serviceKey: typeof(IFileReaderCapability));

        Assert.Single(discovered);
        Assert.Same(plugin, discovered[0]);
        Assert.Same(plugin, byId["tests.runtime.di"]);
        Assert.Contains(formatCapabilities, capability => capability is StandaloneFileFormatCapability);
        Assert.IsType<StandaloneFileFormatCapability>(keyedFormatCapability);
    }

    [Fact]
    public void CommonRuntimeServiceRegistrator_RegistersLoggerFactory()
    {
        using var provider = new DryIoc.Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(provider);
        Assert.NotNull(provider.Resolve<ILoggerFactory>());
    }
}


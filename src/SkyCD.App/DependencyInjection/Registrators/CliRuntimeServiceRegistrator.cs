using System;
using System.Collections.Generic;
using DryIoc;
using SkyCD.Cli;
using Microsoft.Extensions.Logging;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Discovery;

namespace SkyCD.App.DependencyInjection.Registrators;

public sealed class CliRuntimeServiceRegistrator
{
    public void RegisterServices(IRegistrator registrator)
    {
        ArgumentNullException.ThrowIfNull(registrator);

        registrator.RegisterDelegate<ConfiguredPluginInstaller>(static resolver => new ConfiguredPluginInstaller(
            (AppOptionsDocumentRepository)resolver.Resolve<RepositoryManager>().For<AppOptionsDocument>(),
            resolver.Resolve<SkyCD.Runtime.PluginMarketplace.PluginMarketplaceInstance>(),
            resolver.Resolve<ILogger<PluginInstallService>>()), Reuse.Singleton);
        registrator.Register<CliContributionRegistry>(Reuse.Singleton,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterInstance<IReadOnlyCollection<DiscoveredPlugin>>([],
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterInstance<IReadOnlyDictionary<string, DiscoveredPlugin>>(
            new Dictionary<string, DiscoveredPlugin>(StringComparer.OrdinalIgnoreCase),
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }
}


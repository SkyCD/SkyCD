using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Presentation.Scanning;

public sealed class RemoteCatalogProviderRegistry
{
    private readonly Dictionary<string, IRemoteCatalogConnector> providers = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> configuredSchemes = new(StringComparer.OrdinalIgnoreCase);

    private static volatile RemoteCatalogProviderRegistry current = new([]);

    public static RemoteCatalogProviderRegistry Default => current;

    public static void SetEnabledProviders(
        IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders) =>
        current = ForEnabledProviders(enabledProviders);

    internal static RemoteCatalogProviderRegistry ForEnabledProviders(
        IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders)
    {
        var providers = enabledProviders.ToArray();
        var connectors = providers.SelectMany(provider => provider.Connectors)
            .DistinctBy(connector => connector.Scheme, StringComparer.OrdinalIgnoreCase);
        var registry = new RemoteCatalogProviderRegistry(connectors);
        registry.configuredSchemes.UnionWith(providers.Where(provider =>
                provider is IAccountSession or ILiveSource { Type: LiveSourceType.InternetSource })
            .SelectMany(provider => provider.Connectors).Select(connector => connector.Scheme));
        return registry;
    }

    public RemoteCatalogProviderRegistry(
        IEnumerable<IRemoteCatalogConnector> connectors)
    {
        foreach (var connector in connectors)
        {
            providers.Add(connector.Scheme, connector);
        }
    }

    public IReadOnlyCollection<string> Schemes => providers.Keys;

    internal IReadOnlyCollection<string> ManualSchemes => providers.Keys.Where(scheme => !configuredSchemes.Contains(scheme)).ToArray();

    public IRemoteCatalogConnector? Find(string scheme) => providers.GetValueOrDefault(scheme);

    public IRemoteCatalogConnector Get(string scheme) =>
        Find(scheme) ?? throw new RemoteSchemeNotSupportedException(scheme);
}

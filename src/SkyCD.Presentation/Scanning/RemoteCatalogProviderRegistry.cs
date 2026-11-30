using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Presentation.Scanning;

public sealed class RemoteCatalogProviderRegistry
{
    private readonly Dictionary<string, IRemoteCatalogConnector> providers = new(StringComparer.OrdinalIgnoreCase);

    private static volatile RemoteCatalogProviderRegistry current = new([]);

    public static RemoteCatalogProviderRegistry Default => current;

    public static void SetEnabledProviders(IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders) =>
        current = ForEnabledProviders(enabledProviders);

    internal static RemoteCatalogProviderRegistry ForEnabledProviders(IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders)
    {
        var connectors = enabledProviders.SelectMany(provider => provider.Connectors)
            .DistinctBy(connector => connector.Scheme, StringComparer.OrdinalIgnoreCase);
        return new RemoteCatalogProviderRegistry(connectors);
    }

    public RemoteCatalogProviderRegistry(IEnumerable<IRemoteCatalogConnector> connectors)
    {
        foreach (var connector in connectors)
        {
            providers.Add(connector.Scheme, connector);
        }
    }

    public IReadOnlyCollection<string> Schemes => providers.Keys;

    public IRemoteCatalogConnector? Find(string scheme) => providers.GetValueOrDefault(scheme);

    public IRemoteCatalogConnector Get(string scheme) =>
        Find(scheme) ?? throw new RemoteSchemeNotSupportedException(scheme);
}

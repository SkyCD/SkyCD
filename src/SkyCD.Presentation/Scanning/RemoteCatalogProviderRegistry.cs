using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Presentation.Scanning;

public sealed class RemoteCatalogProviderRegistry
{
    private readonly Dictionary<string, IRemoteCatalogConnector> providers = new(StringComparer.OrdinalIgnoreCase);

    private static readonly IRemoteCatalogConnector[] BuiltInConnectors =
    [
        new SmbCatalogConnector(),
        new WebDavCatalogConnector("webdav", 80),
        new WebDavCatalogConnector("webdavs", 443),
    ];

    private static volatile RemoteCatalogProviderRegistry current = new(BuiltInConnectors);

    public static RemoteCatalogProviderRegistry Default => current;

    public static void SetEnabledProviders(IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders) =>
        current = ForEnabledProviders(enabledProviders);

    internal static RemoteCatalogProviderRegistry ForEnabledProviders(IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders)
    {
        var builtInSchemes = BuiltInConnectors.Select(connector => connector.Scheme)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var connectors = enabledProviders.SelectMany(provider => provider.Connectors)
            .Where(connector => !builtInSchemes.Contains(connector.Scheme))
            .DistinctBy(connector => connector.Scheme, StringComparer.OrdinalIgnoreCase);
        return new RemoteCatalogProviderRegistry(connectors.Concat(BuiltInConnectors));
    }

    public RemoteCatalogProviderRegistry(IEnumerable<IRemoteCatalogConnector> connectors)
    {
        foreach (var connector in connectors)
        {
            providers.Add(connector.Scheme, connector);
        }
    }

    public IReadOnlyCollection<string> Schemes => providers.Keys;

    public IRemoteCatalogConnector Get(string scheme) =>
        providers.TryGetValue(scheme, out var provider)
            ? provider
            : throw new RemoteSchemeNotSupportedException(scheme);
}

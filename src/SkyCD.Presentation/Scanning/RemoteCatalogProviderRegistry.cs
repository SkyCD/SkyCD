using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Presentation.Scanning;

public sealed class RemoteCatalogProviderRegistry
{
    private readonly Dictionary<string, IRemoteCatalogConnector> providers = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, IRemoteConnectionUiCapability> uiProviders = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> accountSchemes = new(StringComparer.OrdinalIgnoreCase);

    private static volatile RemoteCatalogProviderRegistry current = new([]);

    public static RemoteCatalogProviderRegistry Default => current;

    public static void SetEnabledProviders(
        IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders,
        IEnumerable<IRemoteConnectionUiCapability>? enabledUiProviders = null) =>
        current = ForEnabledProviders(enabledProviders, enabledUiProviders);

    internal static RemoteCatalogProviderRegistry ForEnabledProviders(
        IEnumerable<IRemoteCatalogConnectorProvider> enabledProviders,
        IEnumerable<IRemoteConnectionUiCapability>? enabledUiProviders = null)
    {
        var providers = enabledProviders.ToArray();
        var connectors = providers.SelectMany(provider => provider.Connectors)
            .DistinctBy(connector => connector.Scheme, StringComparer.OrdinalIgnoreCase);
        var registry = new RemoteCatalogProviderRegistry(
            connectors, enabledUiProviders ?? providers.OfType<IRemoteConnectionUiCapability>());
        registry.accountSchemes.UnionWith(providers.Where(provider => provider is IAccountSession)
            .SelectMany(provider => provider.Connectors).Select(connector => connector.Scheme));
        return registry;
    }

    public RemoteCatalogProviderRegistry(
        IEnumerable<IRemoteCatalogConnector> connectors,
        IEnumerable<IRemoteConnectionUiCapability>? connectionUi = null)
    {
        foreach (var connector in connectors)
        {
            providers.Add(connector.Scheme, connector);
        }

        foreach (var uiProvider in connectionUi ?? [])
        {
            foreach (var scheme in uiProvider.Schemes)
            {
                if (providers.ContainsKey(scheme))
                {
                    uiProviders.TryAdd(scheme, uiProvider);
                }
            }
        }
    }

    public IRemoteConnectionUiCapability? FindUi(string scheme) => uiProviders.GetValueOrDefault(scheme);

    public IReadOnlyCollection<string> Schemes => providers.Keys;

    internal IReadOnlyCollection<string> ManualSchemes => providers.Keys.Where(scheme => !accountSchemes.Contains(scheme)).ToArray();

    public IRemoteCatalogConnector? Find(string scheme) => providers.GetValueOrDefault(scheme);

    public IRemoteCatalogConnector Get(string scheme) =>
        Find(scheme) ?? throw new RemoteSchemeNotSupportedException(scheme);
}

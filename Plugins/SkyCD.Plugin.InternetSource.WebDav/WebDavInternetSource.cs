using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.WebDav.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.WebDav;

public sealed class WebDavInternetSource : IRemoteCatalogConnectorProvider, IRemoteConnectionUiCapability
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } = [new WebDavCatalogConnector("webdav", 80), new WebDavCatalogConnector("webdavs", 443)];

    public IReadOnlyCollection<string> Schemes { get; } = ["webdav", "webdavs"];
}

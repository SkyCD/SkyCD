using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.WebDav.Sources;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Plugin.InternetSource.WebDav;

public sealed class WebDavInternetSource : IRemoteCatalogConnectorProvider
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } = [new WebDavCatalogConnector("webdav", 80), new WebDavCatalogConnector("webdavs", 443)];
}

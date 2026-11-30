using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Smb.Sources;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Plugin.InternetSource.Smb;

public sealed class SmbInternetSource : IRemoteCatalogConnectorProvider
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } = [new SmbCatalogConnector()];
}

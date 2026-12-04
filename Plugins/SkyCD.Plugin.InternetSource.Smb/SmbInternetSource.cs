using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Smb.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Smb;

public sealed class SmbInternetSource : IRemoteCatalogConnectorProvider, IRemoteConnectionUiCapability
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } = [new SmbCatalogConnector()];

    public IReadOnlyCollection<string> Schemes { get; } = ["smb"];
}

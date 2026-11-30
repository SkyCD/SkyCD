using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed class FtpInternetSource : IRemoteCatalogConnectorProvider
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } =
    [
        new FtpCatalogConnector(),
        new FtpCatalogConnector("ftps", 990, RemoteTlsMode.Implicit),
        new SftpCatalogConnector()
    ];
}

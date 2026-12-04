using System;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed class FtpInternetSource : IRemoteCatalogConnectorProvider, IRemoteConnectionUiCapability
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } =
    [
        new FtpCatalogConnector(),
        new FtpCatalogConnector("ftps", 990, RemoteTlsMode.Implicit),
        new SftpCatalogConnector()
    ];

    public IReadOnlyCollection<string> Schemes { get; } = ["ftp", "ftps", "sftp"];


    public object? CreateConnectionFields(RemoteConnectionUiContext context) =>
        string.Equals(context.Scheme, "sftp", StringComparison.OrdinalIgnoreCase)
            ? null
            : new FtpConnectionFields { DataContext = context.TlsSettings };

    public object? CreateConnectionActions(RemoteConnectionUiContext context) =>
        string.Equals(context.Scheme, "sftp", StringComparison.OrdinalIgnoreCase)
            ? null
            : context.CreateStandardAction();
}

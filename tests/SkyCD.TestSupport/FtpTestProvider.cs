using System;
using System.Collections.Generic;
using System.Threading;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.TestSupport;

/// <summary>Provides FTP protocol metadata for host tests without a transport implementation.</summary>
public sealed class FtpTestProvider(object icon) : IRemoteCatalogConnectorProvider
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } =
    [
        new Connector("ftp", 21, RemoteTlsMode.Off, icon),
        new Connector("ftps", 990, RemoteTlsMode.Implicit, icon),
        new Connector("sftp", 22, RemoteTlsMode.Off, icon)
    ];

    private sealed class Connector(string scheme, int port, RemoteTlsMode tlsMode, object icon)
        : IRemoteCatalogConnector
    {
        public object Icon => icon;
        public string Scheme => scheme;
        public int DefaultPort => port;
        public RemoteTlsMode DefaultTlsMode => tlsMode;
        public StringComparer PathComparer => StringComparer.Ordinal;

        public string NormalizePath(string? path) => "/" + (path ?? string.Empty).Replace('\\', '/').Trim('/');

        public bool CanConfirmCredentials(RemoteCredentials credentials)
        {
            if (scheme == "sftp")
            {
                return !string.IsNullOrWhiteSpace(credentials.Username) &&
                       (credentials.AuthMethod == RemoteAuthMethod.PrivateKey
                           ? !string.IsNullOrWhiteSpace(credentials.KeyFilePath)
                           : !string.IsNullOrWhiteSpace(credentials.Password));
            }

            return credentials.Anonymous ||
                   (!string.IsNullOrWhiteSpace(credentials.Username) &&
                    (!string.IsNullOrWhiteSpace(credentials.Password) ||
                     string.Equals(credentials.Username, "anonymous", StringComparison.OrdinalIgnoreCase)));
        }

        public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
            (credentials.Anonymous ? "anonymous" : credentials.Username ?? string.Empty,
                credentials.Password ?? string.Empty);

        public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null,
            string? detail = null) => new(scheme, location.Host, cause, detail);

        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
            CancellationToken cancellationToken) => throw ConnectionFailed(location);
    }
}

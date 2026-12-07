using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.Tests;

internal sealed class SmbTestProvider : IRemoteCatalogConnectorProvider, IRemoteCatalogConnector
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors => [this];
    public object Icon { get; } = new DrawingImage();
    public string Scheme => "smb";
    public int DefaultPort => 445;
    public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;
    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    public string NormalizePath(string? path) => "/" + (path ?? string.Empty).Trim('/');

    public bool CanConfirmCredentials(RemoteCredentials credentials) =>
        credentials.Anonymous ||
        (!string.IsNullOrWhiteSpace(credentials.Username) && !string.IsNullOrWhiteSpace(credentials.Password));

    public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
        (credentials.Username ?? string.Empty, credentials.Password ?? string.Empty);

    public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null, string? detail = null) =>
        new(Scheme, location.Host, cause, detail);

    public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials, CancellationToken cancellationToken) =>
        throw ConnectionFailed(location);
}

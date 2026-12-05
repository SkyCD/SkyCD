using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.App.Connectivity;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.InternetSource.Ftp;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.InternetSource.Smb;
using SkyCD.Plugin.InternetSource.Smb.Sources;
using SkyCD.Plugin.InternetSource.WebDav;
using SkyCD.Plugin.InternetSource.WebDav.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.InternetSource.Ftp")]
[Trait("HostPlugin", "SkyCD.Plugin.InternetSource.Smb")]
[Trait("HostPlugin", "SkyCD.Plugin.InternetSource.WebDav")]
public sealed class RemoteCatalogProviderTests
{
    [Fact]
    public void FtpPluginAdvertisesAllThreeSchemesThroughDiscovery()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(FtpInternetSource).Assembly);
        Assert.Equal("SkyCD.Plugin.InternetSource.Ftp", plugin.Id);
        var provider = Assert.Single(plugin.Capabilities.OfType<IRemoteCatalogConnectorProvider>());
        Assert.Collection(provider.Connectors,
            connector => Assert.Equal("ftp", connector.Scheme),
            connector => Assert.Equal("ftps", connector.Scheme),
            connector => Assert.Equal("sftp", connector.Scheme));
        var connectionUi = Assert.Single(plugin.Capabilities.OfType<IRemoteConnectionUiCapability>());
        Assert.Equal(["ftp", "ftps", "sftp"], connectionUi.Schemes);
    }

    [Fact]
    public void RegistryUsesOnlyEnabledTransportPlugins()
    {
        var registry = RemoteCatalogProviderRegistry.ForEnabledProviders([new SmbInternetSource(), new WebDavInternetSource()]);
        Assert.Equal(["smb", "webdav", "webdavs"], registry.Schemes);
        Assert.Throws<RemoteSchemeNotSupportedException>(() => RemoteLocationParser.Parse("sftp://example.test", registry));

        var webDavOnly = RemoteCatalogProviderRegistry.ForEnabledProviders([new WebDavInternetSource()]);
        Assert.Equal(["webdav", "webdavs"], webDavOnly.Schemes);
        Assert.Empty(RemoteCatalogProviderRegistry.ForEnabledProviders([]).Schemes);
    }

    [Theory]
    [InlineData(typeof(SmbInternetSource), "SkyCD.Plugin.InternetSource.Smb", "smb")]
    [InlineData(typeof(WebDavInternetSource), "SkyCD.Plugin.InternetSource.WebDav", "webdav", "webdavs")]
    public void PluginDiscoveryAdvertisesExpectedSchemes(Type capability, string id, params string[] schemes)
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(capability.Assembly);
        Assert.Equal(id, plugin.Id);
        var provider = Assert.Single(plugin.Capabilities.OfType<IRemoteCatalogConnectorProvider>());
        Assert.Equal(schemes, provider.Connectors.Select(connector => connector.Scheme));
    }

    [Theory]
    [InlineData("example.com", 21, "/")]
    [InlineData("ftp://example.com/a//b/../c/", 21, "/a/c")]
    [InlineData("ftp://example.com:2121/a%20b/", 2121, "/a b")]
    public void Parse_FtpDefaultsAndNormalizesPath(string address, int port, string path)
    {
        var location = RemoteLocationParser.Parse(address);
        Assert.Equal("ftp", location.Scheme);
        Assert.Equal(port, location.Port);
        Assert.Equal(path, location.Path);
    }

    [Theory]
    [InlineData("webdav://example.com/pub", "webdav", 80, "/pub")]
    [InlineData("webdavs://example.com/pub", "webdavs", 443, "/pub")]
    [InlineData("webdav://example.com:8080/a%20b/", "webdav", 8080, "/a b")]
    public void Parse_WebDavSchemesAndNormalizesPath(string address, string scheme, int port, string path)
    {
        var location = RemoteLocationParser.Parse(address);
        Assert.Equal(scheme, location.Scheme);
        Assert.Equal(port, location.Port);
        Assert.Equal(path, location.Path);
    }

    [Fact]
    public void Registry_WebDavSchemes_ResolveToTheWebDavConnector()
    {
        Assert.IsType<WebDavCatalogConnector>(RemoteCatalogProviderRegistry.Default.Get("webdav"));
        Assert.IsType<WebDavCatalogConnector>(RemoteCatalogProviderRegistry.Default.Get("webdavs"));

        // Plain HTTP(S) stays unclaimed so ordinary web pages cannot masquerade as sources.
        Assert.Throws<RemoteSchemeNotSupportedException>(() => RemoteCatalogProviderRegistry.Default.Get("http"));
        Assert.Throws<RemoteSchemeNotSupportedException>(() => RemoteCatalogProviderRegistry.Default.Get("https"));
    }

    [Fact]
    public void Registry_FtpsScheme_UsesImplicitTlsAndPort990()
    {
        var ftps = RemoteCatalogProviderRegistry.Default.Get("ftps");
        Assert.IsType<FtpCatalogConnector>(ftps);
        Assert.Equal(990, ftps.DefaultPort);
        Assert.Equal(RemoteTlsMode.Implicit, ftps.DefaultTlsMode);
        Assert.Equal(RemoteTlsMode.Off, RemoteCatalogProviderRegistry.Default.Get("ftp").DefaultTlsMode);
    }

    [Theory]
    [InlineData(@"\\server\share\path", "/share/path")]
    [InlineData("smb://server/share/path", "/share/path")]
    [InlineData(@"\\server\share\report%20final", "/share/report%20final")]
    [InlineData("smb://server/share/report%2520final", "/share/report%20final")]
    [InlineData(@"\\server\share\a#b", "/share/a#b")]
    [InlineData("smb://server/share/a%23b", "/share/a#b")]
    public void Parse_UncAndSmbAddresses_ResolveToOneLocationModel(string address, string expectedPath)
    {
        var location = RemoteLocationParser.Parse(address);
        Assert.Equal("smb", location.Scheme);
        Assert.Equal("server", location.Host);
        Assert.Equal(445, location.Port);
        Assert.Equal(expectedPath, location.Path);
    }

    [Fact]
    public void Registry_SmbScheme_ResolvesToTheSmbConnector()
    {
        Assert.IsType<SmbCatalogConnector>(RemoteCatalogProviderRegistry.Default.Get("smb"));
        Assert.Equal(445, RemoteCatalogProviderRegistry.Default.Get("smb").DefaultPort);
    }

    [Fact]
    public void Credentials_DoNotExposePasswordInStringRepresentation()
    {
        var credentials = new RemoteCredentials("alice", "secret", false);
        Assert.DoesNotContain("secret", credentials.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Scan_SelectsProviderAndUsesItsPathsAndCredentials()
    {
        var provider = new TestProvider();
        var registry = new RemoteCatalogProviderRegistry([new FtpCatalogConnector(), provider]);
        var location = RemoteLocationParser.Parse("TEST://alice:secret@example.com/root/", registry);
        Assert.Equal("test", location.Scheme);
        Assert.Equal(4321, location.Port);
        Assert.Equal("/ROOT", location.Path);
        Assert.DoesNotContain("alice", location.PublicUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", location.PublicUrl, StringComparison.Ordinal);
        Assert.Equal(9876, RemoteLocationParser.Parse("test://example.com:9876/root", registry).Port);
        Assert.Same(provider, registry.Get("TEST"));

        var login = LoginDialogViewModel.FromAddress("test://alice:secret@example.com/root/", registry);
        Assert.Equal("alice", login.Username);
        Assert.Equal("secret", login.Password);
        Assert.True(login.CanConfirm);
        login.UseAnonymous = true;
        Assert.False(login.CanConfirm);

        var result = new RemoteCatalogScanner(registry).ScanDetailed(new RemoteScanOptions(
            "test://example.com/root/", "alice", "secret", false, null, null, true));
        Assert.Equal("alice", provider.Username);
        Assert.Equal("secret", provider.Password);
        Assert.Equal(["/ROOT", "/ROOT/CHILD"], provider.Listed);
        Assert.Contains(result.Documents, document => document.Name == "file.txt" && document.Size == 42);
        Assert.Equal(3, result.Statistics.Discovered);
    }

    [Fact]
    public void Scan_SecondProviderReconnectsAfterTransientDisconnect()
    {
        var provider = new TestProvider { DropFirstListing = true };
        var registry = new RemoteCatalogProviderRegistry([provider]);
        var result = new RemoteCatalogScanner(registry).ScanDetailed(new RemoteScanOptions(
            "test://example.com/root", "alice", "secret", false, null, null, false,
            new ScanTraversalOptions { MaxRetries = 1, RetryDelay = TimeSpan.Zero }));

        Assert.Equal(2, provider.Connections);
        Assert.Contains(result.Documents, document => document.Name == "file.txt");
        Assert.Equal(0, result.Statistics.Failed);
    }

    [Fact]
    public async Task RemoteScanWaitsAfterDisconnectWhileLocalScanningRemainsAvailable()
    {
        var network = new NetworkAvailability(isOnline: true);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var events = new List<string>();
        var provider = new TestProvider
        {
            BeforeFirstListing = token =>
            {
                started.SetResult();
                Task.Delay(Timeout.InfiniteTimeSpan, token).GetAwaiter().GetResult();
            }
        };
        var scanner = new RemoteCatalogScanner(provider);
        var options = new RemoteScanOptions("test://example.com/root", "alice", "secret", false, null, null, false);
        var operation = network.RunWhenOnlineAsync(
            token => Task.Run(() => scanner.ScanDetailed(options, cancellationToken: token), token),
            () =>
            {
                events.Add("waiting");
                waiting.TrySetResult();
            },
            () => events.Add("restored"),
            timeout.Token);

        await started.Task.WaitAsync(timeout.Token);
        network.SetOnline(false);
        await waiting.Task.WaitAsync(timeout.Token);
        network.SetOnline(false);
        Assert.Equal(1, provider.Connections);
        Assert.False(operation.IsCompleted);

        using var workspace = new TestWorkspace();
        File.WriteAllText(workspace.GetPath("local.txt"), "offline");
        var local = new FolderCatalogScanner().Scan(new FolderScanOptions(workspace.Root));
        Assert.Contains(local, document => document.Name == "local.txt");
        Assert.Equal(1, provider.Connections);

        network.SetOnline(true);
        var result = await operation.WaitAsync(timeout.Token);
        Assert.Contains(result.Documents, document => document.Name == "file.txt");
        Assert.Equal(0, result.Statistics.Failed);
        Assert.Equal(2, provider.Connections);
        Assert.Equal(["waiting", "restored"], events);
    }

    [Fact]
    public void UnsupportedScheme_IsLocalizedTypedAndNeverConnects()
    {
        var provider = new TestProvider();
        var registry = new RemoteCatalogProviderRegistry([provider]);
        var exception = Assert.Throws<RemoteSchemeNotSupportedException>(() =>
            new RemoteCatalogScanner(registry).Scan(new RemoteScanOptions(
                "smb://alice:secret@example.com/root", null, null, false, null, null, false)));
        Assert.Equal("smb", exception.Scheme);
        Assert.Contains("smb", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", exception.Message, StringComparison.Ordinal);
        Assert.Empty(provider.Listed);
        Assert.Throws<RemoteSchemeNotSupportedException>(() => LoginDialogViewModel.FromAddress("smb://example.com", registry));
    }

    [Fact]
    public void Scan_OffersNetworkFolderTargetAndStoresCapturedValues()
    {
        var provider = new TestProvider();
        var registry = new RemoteCatalogProviderRegistry([provider]);
        var mediaTargets = new CapturingMediaTargetProvider();
        var result = new RemoteCatalogScanner(registry, mediaTargets).ScanDetailed(new RemoteScanOptions(
            "test://example.com/root/", "alice", "secret", false, "Remote root", null, false));

        var root = Assert.Single(result.Documents, document => document.ParentId is null);
        Assert.Equal("captured", root.Properties["RemoteFact"]?.ToString());
        Assert.Equal(MediaTargetKind.NetworkFolder, mediaTargets.LastTarget?.Kind);
        Assert.Equal("Remote root", mediaTargets.LastTarget?.Name);
        Assert.StartsWith("test://example.com", mediaTargets.LastTarget?.Location, StringComparison.Ordinal);
    }

    private sealed class CapturingMediaTargetProvider : IMediaTargetMetadataProvider
    {
        public MediaTarget? LastTarget { get; private set; }

        public bool HasProviders => true;

        public Task<IReadOnlyList<MediaTargetProviderCapture>> CaptureAsync(MediaTarget target,
            CancellationToken cancellationToken)
        {
            LastTarget = target;
            return Task.FromResult<IReadOnlyList<MediaTargetProviderCapture>>(
            [
                new("fake", "1", "fake", new MediaTargetCapture(new MediaMetadataSchema("fake", 1, []),
                    [new MediaMetadataValue("RemoteFact", MediaMetadataType.Text, Text: "captured")]))
            ]);
        }
    }

    private sealed class TestProvider : IRemoteCatalogConnector, IRemoteCatalogSession
    {
        public string Scheme => "test";
        public int DefaultPort => 4321;
        public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;
        public StringComparer PathComparer => StringComparer.Ordinal;
        public string? Username { get; private set; }
        public string? Password { get; private set; }
        public bool DropFirstListing { get; init; }
        public Action<CancellationToken>? BeforeFirstListing { get; init; }
        private CancellationToken connectionCancellation;
        public int Connections { get; private set; }
        public List<string> Listed { get; } = [];

        public string NormalizePath(string? path) =>
            string.IsNullOrWhiteSpace(path) || path == "/" ? "/" : path.TrimEnd('/').ToUpperInvariant();

        public bool CanConfirmCredentials(RemoteCredentials credentials) =>
            !credentials.Anonymous && !string.IsNullOrWhiteSpace(credentials.Username) && !string.IsNullOrWhiteSpace(credentials.Password);

        public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
            (credentials.Username!, credentials.Password!);

        public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null, string? detail = null) =>
            new("test", location.Host, cause, detail);

        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials, CancellationToken cancellationToken)
        {
            Connections++;
            connectionCancellation = cancellationToken;
            Username = credentials.Username;
            Password = credentials.Password;
            return this;
        }

        public IReadOnlyList<RemoteEntry> ListDirectory(string path)
        {
            Listed.Add(path);
            if (Listed.Count == 1)
            {
                BeforeFirstListing?.Invoke(connectionCancellation);
                if (DropFirstListing)
                {
                    throw new RemoteConnectionException("test", "Connection lost");
                }
            }

            return path == "/ROOT"
                ? [new RemoteEntry("child", "/root/child/", "/ROOT", true, 0, null, null)]
                : [new RemoteEntry("file.txt", "/ROOT/CHILD/file.txt", "/ROOT/CHILD", false, 42, null, null)];
        }

        public void Dispose()
        {
        }
    }
}

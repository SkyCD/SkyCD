using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.App.InternetSources;
using SkyCD.Documents;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MagixCatalogEntriesTests
{
    [Fact]
    public void MetadataRequestUsesTemporaryFileWithoutChangingCatalogSource()
    {
        var entry = new CatalogDocument
        {
            Id = "manual",
            Name = "manual.pdf",
            Properties = { ["URL"] = "https://dl03-cdn-1.magix.com/manual.pdf" }
        };
        var temporaryPath = Path.Combine("temporary-download", entry.Name);
        var request = MediaExtractionRequest.ForCatalogEntry(entry, _ => Task.FromResult<Stream>(new MemoryStream()),
            temporarySourcePath: temporaryPath, sourceSize: 1024);

        Assert.Equal(temporaryPath, request.SourcePath);
        Assert.Equal(MediaSourceFingerprint.ForCatalogEntry(entry), request.Fingerprint);
        Assert.DoesNotContain("FullName", entry.Properties.Keys);
    }

    [Fact]
    public async Task InstallerKeepsItsSerialAndUrlWhileManualIsASeparateFile()
    {
        var installer = new Uri("https://dl03-cdn-1.magix.com/setup.exe");
        var manual = new Uri("https://dl03-cdn-1.magix.com/manual.pdf");
        var connector = new TestConnector(installer, manual);
        var scanner = new RemoteCatalogScanner(connector);
        var scan = scanner.ScanDetailed(new RemoteScanOptions("magix://account/", "test", null,
            false, "MAGIX", null, false)
        {
            PreserveFileTransferPaths = true
        });
        var entries = scan.Documents;
        Assert.Equal(CatalogDocumentType.NetworkFolder, entries[0].Type);
        entries[0].Properties["Icon"] = "data:image/png;base64,AQID";
        entries[0].Properties[CatalogAccountReader.ProviderKey] = "magix";
        entries[0].Properties[CatalogAccountReader.KeyKey] = "test";

        Assert.Equal("MAGIX", entries[0].Name);
        Assert.DoesNotContain("AccountEmail", entries[0].Properties.Keys);
        Assert.StartsWith("data:image/png;base64,", entries[0].IconGlyph);
        Assert.Equal("Example.exe", entries[1].Name);
        Assert.Equal(CatalogDocument.InstallerIconGlyph, entries[1].IconGlyph);
        Assert.Equal("test-serial", entries[1].Properties["Serial number"]);
        Assert.Equal(installer.AbsoluteUri, entries[1].Properties["URL"]);
        Assert.Equal("manual.pdf", entries[2].Name);
        Assert.Equal(CatalogDocument.PdfDocumentIconGlyph, entries[2].IconGlyph);
        Assert.Equal(manual.AbsoluteUri, entries[2].Properties["URL"]);
        Assert.DoesNotContain("Serial number", entries[2].Properties.Keys);
        const string encrypted = "ciphertext-for-test";
        const string legacyConnectionKey = "SkyCD.InternetSource.EncryptedConnection";
        entries[0].Properties[legacyConnectionKey] = encrypted;
        Assert.True(Assert.Single(CatalogAccountReader.ReadAccountFolders(entries)).HasFolderConnection);
        using var properties = new PropertiesDialogViewModel(entries[0].Id, entries[0].Name, entries[0].IconGlyph,
            string.Empty, entries[0].Properties);
        Assert.DoesNotContain(encrypted, properties.InfoProperties.Values);

        await using var catalog = new MemoryStream();
        var format = new JsonCatalogPlugin();
        var write = await format.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-json",
            Target = catalog,
            Payload = CatalogSaveSnapshot.BuildRows(entries)
        });
        Assert.True(write.Success, write.Error);
        catalog.Position = 0;
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(catalog);
        var reopenedEntries = CatalogImportTests.Extract(payload);
        var reopenedRoot = Assert.Single(reopenedEntries, entry => entry.Name == "MAGIX");
        Assert.Equal(encrypted, reopenedRoot.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey]);
        Assert.DoesNotContain(legacyConnectionKey, reopenedRoot.Properties.Keys);
        Assert.Equal("test-serial", Assert.Single(reopenedEntries, entry => entry.Name == "Example.exe")
            .Properties["Serial number"]);
        Assert.DoesNotContain("Serial number", Assert.Single(reopenedEntries, entry => entry.Name == "manual.pdf")
            .Properties.Keys);

        var filtered = scanner.Scan(new RemoteScanOptions("magix://account/", "test", null,
            false, "MAGIX", "root", false, ScanTraversalOptions.Default with { ExclusionPatterns = ["*.pdf"] }));
        Assert.Equal(2, filtered.Count);
    }

    [Fact]
    public void LegacyAccountEntriesCanBeMatchedWhenTheSharedScannerReturnsANetworkFolder()
    {
        var oldRoot = new CatalogDocument
        {
            Id = "legacy",
            Name = "MAGIX",
            Type = CatalogDocumentType.Folder,
            Properties = { [CatalogAccountReader.ProviderKey] = "magix", [CatalogAccountReader.KeyKey] = "account" }
        };
        var oldEntry = new CatalogDocument
        {
            Id = "old-product",
            Name = "Example",
            ParentId = oldRoot.Id,
            Type = CatalogDocumentType.File,
            Properties =
            {
                [CatalogAccountReader.ProviderKey] = "magix",
                [CatalogAccountReader.KeyKey] = "account",
                ["AccountRecordId"] = "product",
                ["Comment"] = "Keep this note"
            }
        };
        var address = InternetSourceRefreshService.AccountAddress("magix", "account");
        var incoming = new RemoteCatalogScanner(new TestConnector(
            new Uri("https://dl03-cdn-1.magix.com/setup.exe"), new Uri("https://dl03-cdn-1.magix.com/manual.pdf")))
            .Scan(new RemoteScanOptions(address, "account", null, false, "MAGIX", null, false)
            {
                PreserveFileTransferPaths = true
            });
        incoming[0].Properties[InternetSourceRefreshSettings.AddressKey] = address;
        foreach (var document in incoming)
        {
            document.Properties[InternetSourceRefreshSettings.OwnerKey] = oldRoot.Id;
        }

        MagixCatalogMigration.MatchLegacyEntries(oldRoot, incoming);
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([oldRoot, oldEntry]);
        catalog.CompleteInternetSourceRefresh(oldRoot, DateTimeOffset.UtcNow, incoming, error: null);

        var root = Assert.IsType<CatalogDocument>(catalog.GetInternetSource(oldRoot.Id));
        Assert.Equal(CatalogDocumentType.NetworkFolder, root.Type);
        Assert.True(InternetSourceRefreshSettings.IsEnabled(root));
        var entry = Assert.Single(catalog.GetAllCatalogEntries(), document => document.Id == oldEntry.Id);
        Assert.Equal("Example.exe", entry.Name);
        Assert.Equal("Keep this note", entry.Properties["Comment"]);
        Assert.Equal("/product", catalog.GetInternetSourceFile(oldEntry.Id)?.Path);
    }

    [Fact]
    public async Task ManagedConnectorRequestsSignInOnDemandAndPropagatesAuthenticationFailures()
    {
        var connector = new TestConnector(new Uri("https://downloads.invalid/setup.exe"),
            new Uri("https://downloads.invalid/manual.pdf"))
        {
            SignedIn = false
        };
        var registry = new RemoteCatalogProviderRegistry([connector]);
        var address = InternetSourceRefreshService.AccountAddress("magix", "account");
        var location = RemoteLocationParser.Parse(address, registry);
        var scanner = new RemoteCatalogScanner(registry);
        var options = new RemoteScanOptions(address, null, null, false, "MAGIX", null, false);
        Task<CatalogScanResult> ScanAsync() => Task.FromResult(scanner.ScanDetailed(options));

        await Assert.ThrowsAsync<RemoteAuthenticationException>(() => RemoteCatalogScanner.RunWithAuthenticationAsync(
            connector, location, ScanAsync, allowCredentialRequest: false, requestCredentials: false, default));
        Assert.Equal(0, connector.Requests);

        connector.SignInFails = true;
        await Assert.ThrowsAsync<RemoteAuthenticationException>(() => RemoteCatalogScanner.RunWithAuthenticationAsync(
            connector, location, ScanAsync, allowCredentialRequest: true, requestCredentials: false, default));
        Assert.Equal(1, connector.Requests);

        connector.SignInFails = false;
        var result = await RemoteCatalogScanner.RunWithAuthenticationAsync(connector, location, ScanAsync,
            allowCredentialRequest: true, requestCredentials: false, default);
        Assert.Equal(2, connector.Requests);
        Assert.Equal(3, result.Documents.Count);
    }

    [Fact]
    public void CatalogProtectsOnlyThePublicSourceReference()
    {
        var connector = new TestConnector(new Uri("https://downloads.invalid/setup.exe"),
            new Uri("https://downloads.invalid/manual.pdf"));
        var address = InternetSourceRefreshService.AccountAddress("magix", "account");
        var root = new CatalogDocument();
        var previous = CatalogPropertyProtection.CatalogPassword;

        try
        {
            CatalogPropertyProtection.CatalogPassword = "catalog password";
            InternetSourceRefreshService.ProtectCredentialReference(root, connector, address);
            var value = root.Properties[InternetSourceRefreshSettings.ProtectedCredentialReferenceKey];
            Assert.True(CatalogPropertyProtection.IsEncrypted(value));
            Assert.Equal(address, CatalogPropertyProtection.Read(InternetSourceRefreshSettings.ProtectedCredentialReferenceKey, value));
            Assert.False(InternetSourceRefreshSettings.TryReadEncryptedConnection(root.Properties, out _));
            Assert.False(CatalogPropertyProtection.CanUnlock(root.Properties, "different password"));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previous;
        }
    }

    private sealed class TestConnector(Uri installer, Uri manual)
        : IRemoteCatalogConnector, IRemoteCatalogSession, IHasSecretProperties
    {
        public bool SignedIn { get; set; } = true;
        public bool SignInFails { get; set; }
        public int Requests { get; private set; }
        public bool ManagesCredentials => true;
        public string[] SecretPropertiesNames => [];
        public string Scheme => "magix";
        public int DefaultPort => 443;
        public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Implicit;
        public StringComparer PathComparer => StringComparer.Ordinal;
        public object Icon => new();
        public string NormalizePath(string? path) => path ?? "/";
        public bool CanConfirmCredentials(RemoteCredentials credentials) => true;
        public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) =>
            throw new InvalidOperationException("The connector owns the credentials.");

        public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null,
            string? detail = null) => new(Scheme, location.PublicUrl, cause, detail);

        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The connector owns the credentials.");

        public IRemoteCatalogSession Connect(RemoteLocation location, CancellationToken cancellationToken) =>
            SignedIn ? this : throw new RemoteAuthenticationException(Scheme);

        public Task RequestCredentialsAsync(RemoteLocation location, CancellationToken cancellationToken)
        {
            Requests++;
            if (SignInFails)
            {
                throw new RemoteAuthenticationException(Scheme);
            }

            SignedIn = true;
            return Task.CompletedTask;
        }

        public IReadOnlyList<RemoteEntry> ListDirectory(string path) =>
        [
            new("Example.exe", "/product", "/", false, 0, null, null)
            {
                Properties = new Dictionary<string, object?>
                {
                    ["AccountRecordId"] = "product",
                    [CatalogAccountReader.ProviderKey] = "magix",
                    ["Serial number"] = "test-serial",
                    ["URL"] = installer.AbsoluteUri
                }
            },
            new("manual.pdf", "/manual", "/", false, 0, null, null)
            {
                Properties = new Dictionary<string, object?>
                {
                    ["AccountRecordId"] = "manual",
                    [CatalogAccountReader.ProviderKey] = "magix",
                    ["URL"] = manual.AbsoluteUri
                }
            }
        ];

        public void Dispose()
        {
        }
    }
}

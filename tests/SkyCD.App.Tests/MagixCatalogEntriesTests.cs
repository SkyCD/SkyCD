using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkyCD.App.InternetSources;
using SkyCD.Documents;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Accounts;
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
        var plan = AccountCatalogBuilder.BuildPlan(new AccountSessionStatus
        {
            ProviderId = "magix",
            DisplayName = "MAGIX",
            AccountId = "test",
            AccountEmail = "test@example.invalid",
            IsConnected = true,
            Products = [new AccountOwnedProduct { Id = "test-product", Product = "Example", Status = "active" }]
        });
        var products = new Dictionary<string, MagixCatalogProduct>
        {
            ["test-product"] = new("test-serial", [new("Installer", installer, true), new("Manual", manual, false)])
        };
        var entries = MagixCatalogEntries.Build(plan, null, [1, 2, 3], products, ScanTraversalOptions.Default);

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
        var read = await format.ReadAsync(new FileFormatReadRequest { FormatId = "skycd-json", Source = catalog });
        Assert.True(read.Success, read.Error);
        var reopenedEntries = CatalogImportTests.Extract(read.Payload!);
        var reopenedRoot = Assert.Single(reopenedEntries, entry => entry.Name == "MAGIX");
        Assert.Equal(encrypted, reopenedRoot.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey]);
        Assert.DoesNotContain(legacyConnectionKey, reopenedRoot.Properties.Keys);
        Assert.Equal("test-serial", Assert.Single(reopenedEntries, entry => entry.Name == "Example.exe")
            .Properties["Serial number"]);
        Assert.DoesNotContain("Serial number", Assert.Single(reopenedEntries, entry => entry.Name == "manual.pdf")
            .Properties.Keys);

        var filtered = MagixCatalogEntries.Build(plan, "root", null, products,
            ScanTraversalOptions.Default with { ExclusionPatterns = ["*.pdf"] });
        Assert.Equal(2, filtered.Count);
    }
}

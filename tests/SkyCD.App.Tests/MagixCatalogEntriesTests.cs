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

    [Theory]
    [InlineData("https://downloads.magix.com/installer.exe", true)]
    [InlineData("https://downloads.magix.com/installer.exe?token=credential", false)]
    [InlineData("http://downloads.magix.com/installer.exe", false)]
    [InlineData("https://magix.com.example.test/installer.exe", false)]
    public void DirectAssetRequiresAValidatedMagixAddress(string address, bool valid) =>
        Assert.Equal(valid, InternetSourceFile.GetMagixDownloadUri(address) is not null);
}

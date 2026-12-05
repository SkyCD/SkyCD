using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Access.Export;
using SkyCD.Plugin.FileFormat.Html.Export;
using SkyCD.Plugin.FileFormat.Csv.Export;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Markdown.Export;
using SkyCD.Plugin.FileFormat.PlainText.Export;
using SkyCD.Plugin.FileFormat.Xml.Export;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using UCanAccess.File;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Access.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Csv.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Json.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Toml.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Yaml.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Html.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Markdown.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.PlainText.Export")]
[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Xml.Export")]
public sealed class ExportFormatTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("skycd-csv")]
    public async Task CsvCatalog_IsExportOnly(string? selectedFormatId)
    {
        var catalog = new CsvCatalogPlugin();
        var manager = new FileFormatManager([new CsvListExportPlugin(), catalog]);
        var service = new CatalogSaveService(manager);
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.csv");

        Assert.DoesNotContain(manager.GetOpenFormats(), format => format.FormatId == "skycd-csv");
        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() =>
            service.SaveAsync(path, BuildDocuments(), [], confirmLoss: null, selectedFormatId: selectedFormatId));
        Assert.False(File.Exists(path));

        await service.ExportAsync(path, "skycd-csv", BuildDocuments(), []);
        Assert.StartsWith("NodeId,ParentId,Kind,Name,SizeBytes", await File.ReadAllTextAsync(path));
        await using var source = File.OpenRead(path);
        await Assert.ThrowsAsync<FileFormatNotReadableException>(() => manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        }));
    }

    [Fact]
    public void GetExportFilters_ExcludesCatalogSaveFormats()
    {
        var manager = new FileFormatManager(
            [new JsonCatalogPlugin(), new LegacyScdBinaryPlugin(),
                new HtmlCatalogExportPlugin(), new MarkdownCatalogExportPlugin()]);

        var filters = manager.GetExportFilters(out var exports);

        Assert.Equal(["skycd-html", "skycd-json", "skycd-md"], exports.Select(format => format.FormatId));
        Assert.Equal(["*.html", "*.json", "*.md"], filters.Select(filter => filter.Patterns![0]));
        Assert.Contains(manager.GetSaveFormats(), format => format.FormatId == "legacy-scd-binary");
    }

    [Theory]
    [InlineData("skycd-xml-catalog", "Broken_X_Database")]
    [InlineData("skycd-xml-list", "ItemList")]
    public async Task ExportingXmlUsesTheFormatSelectedInThePicker(string formatId, string rootName)
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new XmlCatalogExportPlugin(), new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");

        await service.ExportAsync(target, formatId, BuildDocuments(), []);

        Assert.Equal(rootName, XDocument.Load(target).Root?.Name.LocalName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeniedExport_RetriesOnlyWithAnElevatedCommitAndPreservesSelectedFormat(bool? commitSucceeds)
    {
        if (!OperatingSystem.IsWindows()) return;

        var service = new CatalogSaveService(new FileFormatManager(
            [new XmlCatalogExportPlugin(), new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");
        await File.WriteAllTextAsync(target, "original");
        File.SetAttributes(target, FileAttributes.ReadOnly);
        string? stagedPath = null;

        async Task<bool> CommitAsync(string staged, string destination)
        {
            stagedPath = staged;
            Assert.Equal(target, destination);
            Assert.Equal("original", await File.ReadAllTextAsync(destination));
            Assert.Equal("ItemList", XDocument.Load(staged).Root?.Name.LocalName);
            if (commitSucceeds != true) return false;

            File.SetAttributes(destination, FileAttributes.Normal);
            return ElevatedCatalogSave.Commit(staged, destination) == 0;
        }

        try
        {
            var export = service.ExportWithElevatedRetryAsync(target, "skycd-xml-list", BuildDocuments(), [],
                commitSucceeds.HasValue ? CommitAsync : null);
            if (commitSucceeds == true)
            {
                await export;
                Assert.Equal("ItemList", XDocument.Load(target).Root?.Name.LocalName);
            }
            else
            {
                await Assert.ThrowsAsync<CatalogSaveIOException>(() => export);
                Assert.Equal("original", await File.ReadAllTextAsync(target));
            }

            Assert.Equal(commitSucceeds.HasValue, stagedPath is not null);
            Assert.False(File.Exists(stagedPath));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(target, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task CancelledExport_PreservesDestinationAndDoesNotRequestElevation()
    {
        var service = new CatalogSaveService(new FileFormatManager([new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");
        await File.WriteAllTextAsync(target, "original");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExportWithElevatedRetryAsync(
            target, "skycd-xml-list", BuildDocuments(), [],
            (_, _) => throw new InvalidOperationException("Elevation must not be requested for a cancelled export."),
            new CancellationToken(canceled: true)));

        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
    }

    [Theory]
    [InlineData("export.scd", "skycd-html")]
    [InlineData("export.scd", null)]
    [InlineData("export.xml", null)]
    public async Task InvalidOrAmbiguousExportTargetIsLeftUntouched(string fileName, string? selectedFormatId)
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new LegacyScdBinaryPlugin(), new HtmlCatalogExportPlugin(),
                new XmlCatalogExportPlugin(), new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(fileName);
        await File.WriteAllTextAsync(target, "original");

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(async () =>
            await service.ExportAsync(target, selectedFormatId, BuildDocuments(), []));

        Assert.Equal("original", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ExportCatalogXml_WritesMediaAsDiskWithItsChildren()
    {
        var service = new CatalogSaveService(new FileFormatManager([new XmlCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.xml");
        CatalogDocument[] documents =
        [
            new() { Id = "volume", Name = "Photo Archive", Type = CatalogDocumentType.Media, Size = 123 },
            new() { Id = "photo", ParentId = "volume", Name = "été.jpg", Type = CatalogDocumentType.File, Size = 123 }
        ];

        await service.ExportAsync(target, "skycd-xml-catalog", documents, []);

        var root = XDocument.Load(target).Root!;
        Assert.Equal("Broken_X_Database", root.Name.LocalName);
        var disk = Assert.Single(root.Elements("Disk"));
        Assert.Equal("Photo Archive", (string?)disk.Attribute("Name"));
        Assert.Equal("été.jpg", (string?)Assert.Single(disk.Elements("File")).Attribute("Name"));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "skycd-html")]
    public async Task LossyHtmlExportWritesTheTarget(bool targetExists, string? selectedFormatId)
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new JsonCatalogPlugin(), new HtmlCatalogExportPlugin(), new MarkdownCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.html");
        if (targetExists)
        {
            await File.WriteAllTextAsync(target, "previous export");
        }

        FileFormatDataLossItem[] scope = [new(FileFormatDataLossCategories.Statuses, "statusDefinitions", 13)];
        await service.ExportAsync(target, selectedFormatId, BuildDocuments(), scope);

        Assert.Contains("Track.mp3", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task DesktopExportsIncludeScannedModificationTime()
    {
        const string timestamp = "2024-07-14T09:30:45Z";
        var service = new CatalogSaveService(new FileFormatManager(
        [
            new AccessListExportPlugin(), new PlainTextListExportPlugin(),
            new XmlListExportPlugin(), new XmlCatalogExportPlugin()
        ]));
        using var workspace = new TestWorkspace();
        var documents = BuildDocuments();
        documents[1].Properties["LastWriteTime"] = timestamp;

        var access = workspace.GetPath("export.mdb");
        var text = workspace.GetPath("export.txt");
        var list = workspace.GetPath("list.xml");
        var catalog = workspace.GetPath("catalog.xml");
        await service.ExportAsync(access, "skycd-access-list", documents, []);
        await service.ExportAsync(text, "skycd-txt-list", documents, []);
        await service.ExportAsync(list, "skycd-xml-list", documents, []);
        await service.ExportAsync(catalog, "skycd-xml-catalog", documents, []);

        using var database = Database.Open(access, readOnly: true);
        var table = database.GetTable("ItemList")!;
        var modifiedIndex = Array.IndexOf(table.Columns.Select(column => column.Name).ToArray(), "Modified");
        Assert.Contains(table.Rows(), row => Equals(timestamp, row.ToArray()[modifiedIndex]));
        Assert.Contains("2024-07-14T09:30:45", await File.ReadAllTextAsync(text));
        Assert.Equal(timestamp, Assert.Single(XDocument.Load(list).Descendants("Modified")).Value);
        Assert.Equal(timestamp, (string?)Assert.Single(XDocument.Load(catalog).Descendants("File")).Attribute("Date"));
    }

    [Fact]
    public async Task DesktopXmlExportsIncludeEntryProperties()
    {
        const string dimensions = "4000 × 3000";
        var service = new CatalogSaveService(new FileFormatManager(
            [new XmlListExportPlugin(), new XmlCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var documents = BuildDocuments();
        documents[1].Properties["Dimensions"] = dimensions;

        var list = workspace.GetPath("list.xml");
        var catalog = workspace.GetPath("catalog.xml");
        await service.ExportAsync(list, "skycd-xml-list", documents, []);
        await service.ExportAsync(catalog, "skycd-xml-catalog", documents, []);

        var listXml = XDocument.Load(list);
        var catalogXml = XDocument.Load(catalog);
        Assert.Equal(dimensions, Assert.Single(listXml.Descendants("Dimensions")).Value);
        Assert.Empty(listXml.Descendants("properties"));
        var metadata = Assert.Single(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "Dimensions");
        Assert.Equal(dimensions, (string?)metadata.Attribute("Value"));
        Assert.DoesNotContain(catalogXml.Descendants("Metadata"),
            item => (string?)item.Attribute("Name") == "properties");
    }

    [Fact]
    public async Task DesktopXmlListExportWritesOneSizePerItem()
    {
        var service = new CatalogSaveService(new FileFormatManager([new XmlListExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("list.xml");

        await service.ExportAsync(target, "skycd-xml-list", BuildDocuments(), []);

        var items = XDocument.Load(target).Descendants("Item").ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Single(item.Elements("Size")));
        var file = Assert.Single(items, item => (string?)item.Element("Name") == "Track.mp3");
        Assert.Equal("12345", (string?)file.Element("Size"));
    }

    private static List<CatalogDocument> BuildDocuments() =>
    [
        new()
        {
            Id = "root-1",
            Name = "Root Folder",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music" }
        },
        new()
        {
            Id = "file-1",
            ParentId = "root-1",
            Name = "Track.mp3",
            Type = CatalogDocumentType.File,
            Size = 12345,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music\Track.mp3" }
        }
    ];
}

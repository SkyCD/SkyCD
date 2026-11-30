using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Html.Export;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Markdown.Export;
using SkyCD.Plugin.FileFormat.Xml.Export;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

public sealed class ExportFormatTests
{
    [Fact]
    public void GetExportFilters_ExcludesCatalogSaveFormats()
    {
        var manager = new FileFormatManager(
            [new JsonCatalogPlugin(), new LegacyScdBinaryPlugin(),
                new HtmlCatalogExportPlugin(), new MarkdownCatalogExportPlugin()]);

        var filters = manager.GetExportFilters(out var exports);

        Assert.Equal(["skycd-html", "skycd-md"], exports.Select(format => format.FormatId));
        Assert.Equal(["*.html", "*.md"], filters.Select(filter => filter.Patterns![0]));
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

        var saved = await service.ExportAsync(target, formatId, BuildDocuments(), [], _ => Task.FromResult(true));

        Assert.True(saved);
        Assert.Equal(rootName, XDocument.Load(target).Root?.Name.LocalName);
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
            await service.ExportAsync(target, selectedFormatId, BuildDocuments(), [], _ => Task.FromResult(true)));

        Assert.Equal("original", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ExportingRunsTheSameWriteAsSaveAs_WithDataLossConfirmation()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new JsonCatalogPlugin(), new HtmlCatalogExportPlugin(), new MarkdownCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.html");
        var preview = default(CatalogSavePreview);
        var saved = await service.ExportAsync(target, null, BuildDocuments(), [], assessed =>
        {
            preview = assessed;
            return Task.FromResult(true);
        });

        Assert.True(saved);
        Assert.NotNull(preview);
        Assert.NotEmpty(preview.Items);
        var text = await File.ReadAllTextAsync(target);
        Assert.Contains("Track.mp3", text);
    }

    [Fact]
    public async Task DecliningTheLossConfirmation_LeavesTheExportTargetUntouched()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new HtmlCatalogExportPlugin()]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.html");
        await File.WriteAllTextAsync(target, "original");
        var saved = await service.ExportAsync(target, "skycd-html", BuildDocuments(), [],
            _ => Task.FromResult(false));

        Assert.False(saved);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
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

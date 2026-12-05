using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Csv.Export;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Csv.Export")]
public sealed class CsvContentsStateRoundTripTests
{
    private const string CsvFormatId = "skycd-csv";

    [Fact]
    public async Task Export_AssessesOmittedScanStateAndKeepsExistingHeader()
    {
        using var workspace = new TestWorkspace();
        var documents = CreateMedia();
        var destination = workspace.GetPath("catalog.csv");
        var formats = new FileFormatManager([new CsvCatalogPlugin()]);

        var loss = formats.AssessDataLoss(CsvFormatId, destination, CatalogSaveSnapshot.BuildEntries(documents), []);
        AssertContentsStateWarning(loss);
        await new CatalogSaveService(formats).ExportAsync(destination, CsvFormatId, documents, []);

        var lines = await File.ReadAllLinesAsync(destination);
        Assert.Equal("NodeId,ParentId,Kind,Name,SizeBytes", lines[0]);
        Assert.Equal(4, lines.Length);
        Assert.Contains(lines, line => line.Contains("Unscanned disc", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Partial disc", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("NotScanned", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("Incomplete", StringComparison.Ordinal));
    }

    private static CatalogDocument[] CreateMedia() =>
    [
        new() { Id = "complete", Name = "Complete disc", Type = CatalogDocumentType.Media },
        new()
        {
            Id = "unscanned", Name = "Unscanned disc", Type = CatalogDocumentType.Media,
            ContentsState = CatalogContentsState.NotScanned
        },
        new()
        {
            Id = "partial", Name = "Partial disc", Type = CatalogDocumentType.Media,
            ContentsState = CatalogContentsState.Incomplete
        }
    ];

    private static void AssertContentsStateWarning(IReadOnlyList<FileFormatDataLossItem> items)
    {
        var warning = Assert.Single(items, item => item.Category == FileFormatDataLossCategories.Entries &&
            item.Name == FileFormatDataLossFields.ContentsState);
        Assert.Equal(2, warning.AffectedCount);
        Assert.Contains("Unscanned disc", warning.Sample);
        Assert.Contains("Partial disc", warning.Sample);
        Assert.DoesNotContain("Complete disc", warning.Sample);
    }
}

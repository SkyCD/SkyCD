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

        await using var stream = File.OpenRead(destination);
        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = CsvFormatId,
            Source = stream
        });
        Assert.True(result.Success, result.Error);
        var reopened = CatalogImportTests.Extract(result.Payload!);
        AssertContentsStatesAfterReopen(documents, reopened);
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

    private static void AssertContentsStatesAfterReopen(
        IReadOnlyList<CatalogDocument> source, IReadOnlyList<CatalogDocument> reopened)
    {
        Assert.Equal(source.OrderBy(document => document.Id).Select(document => (document.Id, document.Name, document.Type)),
            reopened.OrderBy(document => document.Id).Select(document => (document.Id, document.Name, document.Type)));
        Assert.All(reopened, document => Assert.Equal(CatalogContentsState.Known, document.ContentsState));
    }
}

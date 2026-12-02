using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.Plugin.FileFormat.Toml;
using SkyCD.Plugin.FileFormat.Xml;
using SkyCD.Plugin.FileFormat.Yaml;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Feature.Split.Tests;

public sealed class SplitFormatRoundTripTests
{
    [Theory]
    [InlineData("skycd-csv", ".csv")]
    [InlineData("skycd-json", ".json")]
    [InlineData("skycd-toml", ".toml")]
    [InlineData("skycd-xml", ".xml")]
    [InlineData("skycd-yaml", ".yaml")]
    [InlineData("skycd-yaml", ".yml")]
    [InlineData("legacy-ascd", ".ascd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task Split_ProducesReopenablePartsWithEveryEntryInOrder(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var documents = Enumerable.Range(1, 5).Select(index => new CatalogDocument
        {
            Id = $"file-{index}",
            Name = $"File{index}.txt",
            Type = CatalogDocumentType.File,
            Size = index
        }).ToArray();
        var manager = new FileFormatManager([
            new CsvCatalogPlugin(), new CsvListExportPlugin(), new JsonCatalogPlugin(),
            new TomlCatalogPlugin(), new XmlCatalogPlugin(), new YamlCatalogPlugin(),
            new LegacyAscdPlugin(), new LegacyCscdPlugin(), new LegacyScdPlugin(), new LegacyScdBinaryPlugin()
        ]);
        var catalog = new TestCatalog(documents, manager);
        Assert.Contains(catalog.SaveHost.GetRewritableFormats(),
            format => format.FormatId == formatId && format.Extensions.Contains(extension));
        Assert.DoesNotContain(catalog.SaveHost.GetRewritableFormats(), format => format.FormatId == "skycd-csv-list");

        var result = await new SplitPlanner(catalog.SaveHost).SplitAsync(catalog.Entries(), new SplitRequest
        {
            SourceName = "catalog",
            OutputFolder = workspace.Root,
            FileNamePattern = "part #N" + extension,
            FormatId = formatId,
            MaxEntriesPerPart = 2
        }, _ => Task.FromResult(true));

        Assert.Equal([2, 2, 1], result.Parts.Select(part => part.EntryCount));
        Assert.Equal(["part #1" + extension, "part #2" + extension, "part #3" + extension],
            result.Parts.Select(part => Path.GetFileName(part.Path)));

        var readFormatId = formatId == "legacy-scd-binary" ? "legacy-scd" : formatId;
        var expectedParts = documents.Chunk(2).ToArray();
        for (var index = 0; index < result.Parts.Count; index++)
        {
            var part = result.Parts[index];
            await using var stream = File.OpenRead(part.Path);
            if (formatId == "legacy-scd-binary")
            {
                var header = new byte[12];
                await stream.ReadExactlyAsync(header);
                Assert.Equal("# SkyCD File"u8.ToArray(), header);
                stream.Position = 0;
            }

            var reopened = await manager.ReadAsync(new FileFormatReadRequest
            {
                FormatId = readFormatId,
                FileName = Path.GetFileName(part.Path),
                Source = stream
            });
            Assert.True(reopened.Success, reopened.Error);
            Assert.Equal(expectedParts[index].Select(document => (document.Name, (long?)document.Size)),
                ReadEntries(reopened.Payload));
        }
    }

    private static IEnumerable<(string Name, long? Size)> ReadEntries(object? payload) => payload switch
    {
        JsonElement json => json.EnumerateArray().Select(entry =>
            (entry.GetProperty("name").GetString()!, (long?)entry.GetProperty("size").GetInt64())),
        IReadOnlyList<Dictionary<string, object?>> rows => rows.Select(row =>
            ((string)row["name"]!, (long?)Convert.ToInt64(
                row.TryGetValue("sizeBytes", out var size) ? size : row["size"]))),
        LegacyScdCatalog scd => scd.Entries.Select(entry => (entry.Path, entry.SizeBytes)),
        LegacyCscdCatalog cscd => cscd.Entries.Select(entry => (entry.Path, entry.SizeBytes)),
        _ => throw new InvalidOperationException($"Unexpected split output payload type: {payload?.GetType()}.")
    };
}

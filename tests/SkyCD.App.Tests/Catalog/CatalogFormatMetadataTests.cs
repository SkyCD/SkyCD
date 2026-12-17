using SkyCD.SDK.Services;
using SkyCD.Core.Catalog;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.App;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using System.Text.Json;
using SkyCD.Presentation.Catalog;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogFormatMetadataTests
{
    [Fact]
    public void PreservesPluginMetadataOnlyForItsOwnFormat()
    {
        var source = new CatalogFileImport([], new Dictionary<string, JsonElement>
        {
            ["cdcatalogexpert.catalog"] = JsonSerializer.SerializeToElement(new { name = "My catalog" }),
            ["importSummary"] = JsonSerializer.SerializeToElement("temporary"),
            ["tagDefinitions"] = JsonSerializer.SerializeToElement(new[] { "tag" })
        });
        var metadata = CatalogFormatMetadata.Capture(source, "zdc");
        var existing = new Dictionary<string, object?> { ["tagDefinitions"] = "host" };

        var sameFormat = metadata.Merge("ZDC", existing)!;
        Assert.Equal("My catalog", ((JsonElement)sameFormat["cdcatalogexpert.catalog"]!).GetProperty("name").GetString());
        Assert.Equal("host", sameFormat["tagDefinitions"]);
        Assert.False(sameFormat.ContainsKey("importSummary"));
        Assert.Empty(metadata.GetLoss("ZDC"));
        Assert.Same(existing, metadata.Merge("other", existing));
        Assert.Equal("cdcatalogexpert.catalog", Assert.Single(metadata.GetLoss("other")).Name);
    }
    [Fact]
    public async Task Save_PassesMetadataBackToItsWriter()
    {
        using var workspace = new TestWorkspace();
        var writer = new MetadataWriter();
        var service = new CatalogSaveService(new FileFormatManager([writer]));
        var source = new CatalogFileImport([], new Dictionary<string, JsonElement>
        {
            ["format.catalog"] = JsonSerializer.SerializeToElement(new { name = "Original" })
        });
        var saved = await service.SaveWithFormatAsync(workspace.GetPath("catalog.test"), [], [],
            _ => Task.FromResult(true), selectedFormatId: "metadata-test",
            sourceMetadata: CatalogFormatMetadata.Capture(source, "metadata-test"));

        Assert.Equal("metadata-test", saved);
        Assert.Equal("Original", ((JsonElement)writer.Metadata!["format.catalog"]!).GetProperty("name").GetString());
    }

    [Fact]
    public async Task SaveToAnotherFormat_RequiresConfirmationOfMetadataLoss()
    {
        using var workspace = new TestWorkspace();
        var writer = new MetadataWriter();
        var service = new CatalogSaveService(new FileFormatManager([writer]));
        var source = new CatalogFileImport([], new Dictionary<string, JsonElement>
        {
            ["format.catalog"] = JsonSerializer.SerializeToElement(new { name = "Original" })
        });
        var metadata = CatalogFormatMetadata.Capture(source, "other-format");
        var destination = workspace.GetPath("catalog.test");
        var saved = await service.SaveWithFormatAsync(destination, [], [], preview =>
        {
            Assert.Contains(preview.Items, item => item.Name == "format.catalog");
            return Task.FromResult(false);
        }, selectedFormatId: "metadata-test", sourceMetadata: metadata);

        Assert.Null(saved);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task ExportToAnotherFormat_RequiresConfirmationOfMetadataLoss()
    {
        using var workspace = new TestWorkspace();
        var exporter = new MetadataExporter();
        var service = new CatalogSaveService(new FileFormatManager([exporter]));
        var source = new CatalogFileImport([], new Dictionary<string, JsonElement>
        {
            ["format.catalog"] = JsonSerializer.SerializeToElement(new { name = "Original" })
        });
        var destination = workspace.CreateFile("catalog.test", "unchanged");
        var exported = await service.ExportWithElevatedRetryAsync(destination, "metadata-export", [], [], null,
            sourceMetadata: CatalogFormatMetadata.Capture(source, "other-format"), confirmLoss: preview =>
            {
                Assert.Contains(preview.Items, item => item.Name == "format.catalog");
                return Task.FromResult(false);
            });

        Assert.Null(exported);
        Assert.Equal("unchanged", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task Conversion_PreservesMetadataForTheSameFormat()
    {
        using var workspace = new TestWorkspace();
        var plugin = new MetadataWriter();
        var formats = new FileFormatManager([plugin]);
        var source = workspace.CreateFile("source.test", "source");
        var destination = workspace.GetPath("copy.test");

        var result = await new CatalogConversion(formats).ConvertAsync(source, destination,
            "metadata-test", "metadata-test", overwrite: false, CancellationToken.None);

        Assert.Equal("Original", ((JsonElement)plugin.Metadata!["format.catalog"]!).GetProperty("name").GetString());
        Assert.DoesNotContain(result.Loss, item => item.Name == "format.catalog");
    }

    private sealed class MetadataExporter : IFileExporter
    {
        public FileFormatDescriptor SupportedFormat => new("metadata-export", "Metadata export", [".test"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken)
        {
            await File.WriteAllTextAsync(destinationPath, "exported", cancellationToken);
            return 8;
        }
    }

    private sealed class MetadataWriter : IFileWriter, IFileReader
    {
        public FileFormatDescriptor SupportedFormat => new("metadata-test", "Metadata test", [".test"], [], true, true);
        public IReadOnlyDictionary<string, object?>? Metadata { get; private set; }

        public FileReadResult ReadAsync(string sourcePath, CancellationToken cancellationToken) =>
            new(ReadRecords(), new Dictionary<string, object?>
            {
                ["format.catalog"] = new Dictionary<string, object?> { ["name"] = "Original" }
            });

        private static async IAsyncEnumerable<CatalogRecord> ReadRecords()
        {
            await Task.CompletedTask;
            yield return new CatalogRecord("item", "Item", CatalogRecordKind.Folder);
        }

        public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken)
        {
            Metadata = metadata;
            await File.WriteAllTextAsync(destinationPath, "test", cancellationToken);
            return 4;
        }
    }

}

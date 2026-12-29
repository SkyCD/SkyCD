using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.Presentation.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;


using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.TestFixtures;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed partial class FileFormatCompatibilityTests
{
    [Theory]
    [InlineData("catalog.ascd")]
    public async Task SaveAndReopen_PreservesEntryScanState(string fileName)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        CatalogDocument[] documents =
        [
            new() { Id = "unscanned", Name = "Unscanned disc", Type = CatalogDocumentType.Media,
                ContentsState = CatalogContentsState.NotScanned },
            new() { Id = "partial", Name = "Partly scanned disc", Type = CatalogDocumentType.Media,
                ContentsState = CatalogContentsState.Incomplete }
        ];
        var path = workspace.GetPath(fileName);

        var saved = await new CatalogSaveService(manager).SaveAsync(path, documents, new FileFormatDataLossCollection(),
            preview => throw new InvalidOperationException($"Unexpected save loss for {preview.FormatDisplayName}."));

        Assert.True(saved);
        var entries = await ReadEntriesAsync(manager, path);
        Assert.Equal(documents.Length, entries.Count);
        foreach (var document in documents)
        {
            Assert.Equal(document.ContentsState, Assert.Single(entries, entry => entry.Id == document.Id).ContentsState);
        }
    }

    [Theory]
    [InlineData("capture.ascd")]
    public async Task SaveAndReopen_PreservesCapturePauseAndSourceIdentity(string fileName)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var folder = new CatalogDocument { Id = "capture", Name = "Street", Type = CatalogDocumentType.Folder };
        folder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
        {
            ["isEnabled"] = false
        };
        folder.Properties["skycd.live_source_type"] = "capture.street";
        var path = workspace.GetPath(fileName);

        Assert.True(await new CatalogSaveService(manager).SaveAsync(path, [folder], new FileFormatDataLossCollection(), _ => Task.FromResult(true)));
        var reopened = Assert.Single(await ReadEntriesAsync(manager, path));
        Assert.False(CatalogItemProjection.IsSourceEnabled(reopened));
        Assert.Equal("capture.street", reopened.Properties["skycd.live_source_type"]?.ToString());
    }

    [Fact]
    public async Task ExistingJsonCatalog_IsExportOnlyEvenWhenTheReaderIsSelectedExplicitly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", "catalog-v1.json");
        var manager = new FileFormatManager(CreateProviders());
        Assert.DoesNotContain(manager.GetCatalogSaveFormats(), format => format.Extensions.Contains(".json"));
        Assert.Throws<UnsupportedFileFormatException>(() => manager.GetReaderFor(path, null));

        await Assert.ThrowsAsync<FileFormatNotReadableException>(() => manager.ReadCatalog(path, "skycd-json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportAscdToJson_PreservesItemProperties(bool convertBackToJson)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var folder = new CatalogDocument { Id = "capture", Name = "Street", Type = CatalogDocumentType.Folder };
        folder.Properties[KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
        {
            ["isEnabled"] = false
        };
        folder.Properties["skycd.live_source_type"] = "capture.street";
        var sourcePath = workspace.GetPath("source.ascd");
        Assert.True(await new CatalogSaveService(manager).SaveAsync(sourcePath, [folder], new FileFormatDataLossCollection(), _ => Task.FromResult(true)));

        var ascdPath = workspace.GetPath("copy.ascd");
        await WriteImportAsync(manager, "advanced-skycd", ascdPath, await ReadImportAsync(manager, sourcePath));
        var import = await ReadImportAsync(manager, ascdPath);
        var reopened = Assert.Single(CatalogImport.ExtractCatalogEntriesForFormat(import, "advanced-skycd", () => { }));
        if (convertBackToJson)
        {
            var jsonPath = workspace.GetPath("reopened.json");
            await WriteImportAsync(manager, "skycd-json", jsonPath, import);
            await using var jsonStream = File.OpenRead(jsonPath);
            reopened = Assert.Single(CatalogImportTests.Extract(await CatalogImportTests.ReadExportedJsonPayloadAsync(jsonStream)));
        }

        Assert.False(CatalogItemProjection.IsSourceEnabled(reopened));
        Assert.Equal("capture.street", reopened.Properties["skycd.live_source_type"]);
    }


    [Theory]
    [InlineData("skycd-json", "catalog.json")]
    public async Task ExportOnlyFormats_StillExportAndRejectReading(string format, string name)
    {
        var manager = new FileFormatManager(CreateProviders());
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(name);
        CatalogItem[] records =
        [
            new("1", "Root", CatalogItemKind.Folder),
            new("2", "Track.mp3", CatalogItemKind.File) { ParentId = "1", Size = 42 }
        ];
        Assert.Equal(format, manager.ResolveFormatId(null, name, forWrite: true));
        await manager.WriteCatalogFileAsync(format, target, new CatalogItemCollection(records));
        var text = await File.ReadAllTextAsync(target);
        Assert.Contains("Root", text);
        Assert.Contains("Track.mp3", text);
        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() => manager.ReadCatalog(target));
    }

    [Theory]
    [InlineData("settings.json", "{\"theme\":\"dark\"}")]
    [InlineData("settings.toml", "theme = 'dark'")]
    [InlineData("settings.xml", "<settings><theme>dark</theme></settings>")]
    [InlineData("settings.yaml", "theme: dark")]
    [InlineData("settings.csv", "Key,Value\ntheme,dark")]
    public async Task UnrelatedStructuredFiles_AreNotOpenedAsSkyCdCatalogs(string name, string content)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile(name, content);
        var service = new CatalogLoadService(new FileFormatManager(CreateProviders().Where(capability => capability switch
        {
            IFileReaderCapability reader => reader.SupportedFormat.FormatId.StartsWith("skycd-", StringComparison.Ordinal),
            IFileWriterCapability writer => writer.SupportedFormat.FormatId.StartsWith("skycd-", StringComparison.Ordinal),
            _ => false
        })));

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() =>
            service.LoadAsync(path, (_, _) => true, new Progress<int>()));
    }


    private static async Task<CatalogFileImport> ReadImportAsync(FileFormatManager manager, string path, string? formatId = null) =>
        await CatalogFileImport.ReadAsync(await manager.ReadCatalog(path, formatId), CancellationToken.None);

    private static async Task<IReadOnlyList<CatalogDocument>> ReadEntriesAsync(FileFormatManager manager, string path,
        string? formatId = null)
    {
        formatId ??= manager.GetReaderFor(path).SupportedFormat.FormatId;
        return CatalogImport.ExtractCatalogEntriesForFormat(await ReadImportAsync(manager, path, formatId), formatId, () => { });
    }

    private static Task WriteImportAsync(FileFormatManager manager, string formatId, string path, CatalogFileImport import) =>
        manager.WriteCatalogFileAsync(formatId, path, new CatalogItemCollection(import.Records,
            new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(
                import.Sections.ToDictionary(section => section.Key, section => (object?)section.Value))));

    private static SkyCD.SDK.Plugins.IPluginCapability[] CreateProviders() =>
    [
        LegacyAscdReaderFixture.CreateReader(),
        new NativeJsonExportFixture(),
    ];
}

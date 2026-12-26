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

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("legacy-scd", "catalog-sample.scd", "catalog.scd")]
    [InlineData("legacy-cscd", "catalog-sample.cscd", "catalog.cscd")]
    [InlineData("skycd-m3u", "catalog-playlist.m3u8", "catalog.m3u8")]
    [InlineData("skycd-m3u", "catalog-playlist.m3u8", "catalog.m3u")]
    [InlineData("skycd-pls", "catalog-playlist.pls", "catalog.pls")]
    [InlineData("skycd-xspf", "catalog-playlist.xspf", "catalog.xspf")]
    [InlineData("skycd-tar", "sample.tar", "catalog.tar")]
    [InlineData("skycd-tar", "sample.tar.gz", "catalog.TAR.GZ")]
    [InlineData("skycd-tar", "sample.tar.gz", "catalog.tgz")]
    public async Task SupportedFormat_ReadsImportsAndRoundTripsWhenWritable(string format, string fixture, string fileName)
    {
        var manager = new FileFormatManager(CreateProviders());
        Assert.Equal(format, manager.GetReaderFor(fileName).SupportedFormat.FormatId);
        Assert.Equal(format, manager.ResolveFormatId(null, fileName, forWrite: false));
        var path = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", fixture);
        var import = await ReadImportAsync(manager, path, format);
        var entries = CatalogImport.ExtractCatalogEntriesForFormat(import, format, () => { });
        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Name)));
        Assert.All(entries.Where(entry => entry.ParentId is not null), entry => Assert.Contains(entries, parent => parent.Id == entry.ParentId));
        CatalogImportTests.Persist(entries);

        if (format is "skycd-tar")
        {
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.Folder);
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.File && entry.Size > 0);
        }

        if (!manager.GetWritableFormats().Any(writer => writer.FormatId == format))
        {
            return;
        }

        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(fileName);
        await WriteImportAsync(manager, format, target, import);
        var roundTrip = await ReadEntriesAsync(manager, target, format);
        Assert.Equal(entries.Select(entry => entry.Name), roundTrip.Select(entry => entry.Name));
        Assert.Equal(entries.Select(entry => entry.Type), roundTrip.Select(entry => entry.Type));
        Assert.Equal(entries.Select(entry => entry.Size), roundTrip.Select(entry => entry.Size));
    }
#endif

    [Theory]
    [InlineData("skycd-json", "catalog.json")]
#if MARKETPLACE_CONFORMANCE
    [InlineData("skycd-html", "catalog.html")]
    [InlineData("skycd-md", "catalog.md")]
    [InlineData("skycd-toml", "catalog.toml")]
    [InlineData("skycd-yaml", "catalog.yaml")]
    [InlineData("skycd-yaml", "catalog.yml")]
#endif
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

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task WinCatalogCsv_ReadsAndImportsThroughFileFormatManager()
    {
        var manager = new FileFormatManager(CreateProviders());
        var fixture = "wincatalog-standard-en.csv";
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", fixture);
        Assert.Equal("wincatalog-csv", manager.GetReaderFor(fixturePath).SupportedFormat.FormatId);
        var entries = await ReadEntriesAsync(manager, fixturePath);
        Assert.NotEmpty(entries);
        CatalogImportTests.Persist(entries);
    }
#endif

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
#if MARKETPLACE_CONFORMANCE
        new SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyScdPlugin(),
        SkyCD.TestFixtures.LegacyCscdFixture.Create(),
        new SkyCD.Plugin.FileFormat.Csv.Export.CsvCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.WinCatalog.Csv.WinCatalogCsvPlugin(),
        new SkyCD.Plugin.FileFormat.Katalog.CsvIdx.KatalogCsvIdxPlugin(),
        new SkyCD.Plugin.FileFormat.Yaml.Export.YamlCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Toml.Export.TomlCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.M3u.M3uCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.Pls.PlsCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.Xspf.XspfCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Tar.TarArchiveIndexPlugin(),
        new SkyCD.Plugin.FileFormat.Html.Export.HtmlCatalogExportPlugin(),
        new SkyCD.Plugin.FileFormat.Markdown.Export.MarkdownCatalogExportPlugin(new TestTranslationRegistry())
#endif
    ];
}

using SkyCD.Presentation.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class FileFormatCompatibilityTests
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

        var saved = await new CatalogSaveService(manager).SaveAsync(path, documents, [],
            preview => throw new InvalidOperationException($"Unexpected save loss for {preview.FormatDisplayName}."));

        Assert.True(saved);
        var entries = await ReadEntriesAsync(manager, path);
        Assert.Equal(documents.Length + 1, entries.Count);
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
        folder.Properties["CapturePaused"] = true;
        folder.Properties["SkyCD.Capture.SourceId"] = "street-1";
        var path = workspace.GetPath(fileName);

        Assert.True(await new CatalogSaveService(manager).SaveAsync(path, [folder], [], _ => Task.FromResult(true)));
        var reopened = Assert.Single(await ReadEntriesAsync(manager, path), entry => entry.Id == "capture");
        Assert.True(bool.Parse(reopened.Properties["CapturePaused"]!.ToString()!));
        Assert.Equal("street-1", reopened.Properties["SkyCD.Capture.SourceId"]?.ToString());
    }

    [Fact]
    public void ExistingJsonCatalog_IsExportOnlyEvenWhenTheReaderIsSelectedExplicitly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", "catalog-v1.json");
        var manager = new FileFormatManager(CreateProviders());
        Assert.DoesNotContain(manager.GetCatalogSaveFormats(), format => format.Extensions.Contains(".json"));
        Assert.Throws<UnsupportedFileFormatException>(() => manager.GetReaderFor(path, null));

        Assert.Throws<FileFormatNotReadableException>(() => manager.ReadCatalog(path, "skycd-json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportAscdToJson_PreservesItemProperties(bool convertBackToJson)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var folder = new CatalogDocument { Id = "capture", Name = "Street", Type = CatalogDocumentType.Folder };
        folder.Properties["CapturePaused"] = true;
        folder.Properties["SkyCD.Capture.SourceId"] = "street & 1";
        var sourcePath = workspace.GetPath("source.ascd");
        Assert.True(await new CatalogSaveService(manager).SaveAsync(sourcePath, [folder], [], _ => Task.FromResult(true)));

        var ascdPath = workspace.GetPath("copy.ascd");
        await WriteImportAsync(manager, "legacy-ascd", ascdPath, await ReadImportAsync(manager, sourcePath));
        var import = await ReadImportAsync(manager, ascdPath);
        var reopened = Assert.Single(CatalogImport.ExtractCatalogEntriesForFormat(import, "legacy-ascd", () => { }), entry => entry.Id == "capture");
        if (convertBackToJson)
        {
            var jsonPath = workspace.GetPath("reopened.json");
            await WriteImportAsync(manager, "skycd-json", jsonPath, import);
            await using var jsonStream = File.OpenRead(jsonPath);
            reopened = Assert.Single(CatalogImportTests.Extract(await CatalogImportTests.ReadExportedJsonPayloadAsync(jsonStream)));
        }

        Assert.True(Assert.IsType<bool>(reopened.Properties["CapturePaused"]));
        Assert.Equal("street & 1", reopened.Properties["SkyCD.Capture.SourceId"]);
    }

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

    [Theory]
    [InlineData("skycd-html", "catalog.html")]
    [InlineData("skycd-md", "catalog.md")]
    [InlineData("skycd-json", "catalog.json")]
    [InlineData("skycd-toml", "catalog.toml")]
    [InlineData("skycd-yaml", "catalog.yaml")]
    [InlineData("skycd-yaml", "catalog.yml")]
    public async Task ExportOnlyFormats_StillExportAndRejectReading(string format, string name)
    {
        var manager = new FileFormatManager(CreateProviders());
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(name);
        CatalogRecord[] records =
        [
            new("1", "Root", CatalogRecordKind.Folder),
            new("2", "Track.mp3", CatalogRecordKind.File) { ParentId = "1", Size = 42 }
        ];
        Assert.Equal(format, manager.ResolveFormatId(null, name, forWrite: true));
        await manager.WriteCatalogFileAsync(format, target, records.ToAsyncEnumerable());
        var text = await File.ReadAllTextAsync(target);
        Assert.Contains("Root", text);
        Assert.Contains("Track.mp3", text);
        Assert.Throws<UnsupportedFileFormatException>(() => manager.ReadCatalog(target));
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
            IFileReader reader => reader.SupportedFormat.FormatId.StartsWith("skycd-", StringComparison.Ordinal),
            IFileWriter writer => writer.SupportedFormat.FormatId.StartsWith("skycd-", StringComparison.Ordinal),
            _ => false
        })));

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() =>
            service.LoadAsync(path, (_, _) => true, new Progress<int>()));
    }

    [Theory]
    [InlineData("ftpz.ascd", CatalogDocumentType.NetworkFolder, 10911)]
    [InlineData("my-documents.ascd", CatalogDocumentType.Folder, 3438)]
    public async Task HistoricalAscd_LoadsVisibleRootsAndBrowsableChildren(string file, CatalogDocumentType rootType, int count)
    {
        var service = new CatalogLoadService(new FileFormatManager(CreateProviders()));
        await service.LoadAsync(Path.Combine(AppContext.BaseDirectory, "FormatFixtures", file), (payload, _) =>
        {
            var entries = CatalogImportTests.Extract(payload!);
            Assert.Equal(count, entries.Count);
            var roots = entries.Where(entry => entry.ParentId is null).ToArray();
            Assert.NotEmpty(roots);
            Assert.All(roots, entry => Assert.Equal(rootType, entry.Type));
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.File);
            CatalogImportTests.Persist(entries, vm =>
            {
                Assert.Equal(roots.Select(entry => entry.Id).Order(), vm.TreeNodes.Select(node => node.Key).Order());
                Assert.NotEmpty(vm.TreeNodes.First().Children);
                Assert.NotEmpty(vm.BrowserItems);
                var child = vm.BrowserItems.First(entry => entry.Type == CatalogDocumentType.Folder);
                vm.SelectedBrowserItem = child;
                vm.NavigateToFolderCommand.Execute(null);
                Assert.Equal(child.Id, vm.SelectedTreeNode!.Key);
                Assert.NotEmpty(vm.BrowserItems);
            });
            return entries.Count;
        }, new Progress<int>());
    }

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

    private static Task<CatalogFileImport> ReadImportAsync(FileFormatManager manager, string path, string? formatId = null) =>
        CatalogFileImport.ReadAsync(manager.ReadCatalog(path, formatId), CancellationToken.None);

    private static async Task<IReadOnlyList<CatalogDocument>> ReadEntriesAsync(FileFormatManager manager, string path,
        string? formatId = null)
    {
        formatId ??= manager.GetReaderFor(path).SupportedFormat.FormatId;
        return CatalogImport.ExtractCatalogEntriesForFormat(await ReadImportAsync(manager, path, formatId), formatId, () => { });
    }

    private static Task WriteImportAsync(FileFormatManager manager, string formatId, string path, CatalogFileImport import) =>
        manager.WriteCatalogFileAsync(formatId, path, import.Records.ToAsyncEnumerable(),
            import.Sections.ToDictionary(section => section.Key, section => (object?)section.Value));

    private static SkyCD.SDK.Capabilities.IPluginCapability[] CreateProviders() =>
    [
        new SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyScdPlugin(),
        new SkyCD.Plugin.FileFormat.CompressedTextSkyCD.LegacyCscdPlugin(),
        LegacyAscdReaderFixture.CreateReader(),
        new NativeJsonExportFixture(),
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
        new SkyCD.Plugin.FileFormat.Markdown.Export.MarkdownCatalogExportPlugin()
    ];
}

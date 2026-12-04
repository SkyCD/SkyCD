using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.TestSupport;
using Xunit;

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
        await using var source = File.OpenRead(path);
        var result = await manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = string.Empty,
            Source = source,
            FileName = fileName
        });
        Assert.True(result.Success, result.Error);
        var entries = CatalogImportTests.Extract(result.Payload!);
        Assert.Equal(documents.Length, entries.Count);
        foreach (var document in documents)
        {
            Assert.Equal(document.ContentsState, Assert.Single(entries, entry => entry.Id == document.Id).ContentsState);
        }
    }

    [Theory]
    [InlineData("capture.ascd")]
    [InlineData("capture.skycd")]
    public async Task SaveAndReopen_PreservesCapturePauseAndSourceIdentity(string fileName)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var folder = new CatalogDocument { Id = "capture", Name = "Street", Type = CatalogDocumentType.Folder };
        folder.Properties["CapturePaused"] = true;
        folder.Properties["SkyCD.Capture.SourceId"] = "street-1";
        var path = workspace.GetPath(fileName);

        Assert.True(await new CatalogSaveService(manager).SaveAsync(path, [folder], [], _ => Task.FromResult(true)));
        await using var source = File.OpenRead(path);
        var result = await manager.ReadAsync(new FileFormatReadRequest { FormatId = string.Empty, Source = source, FileName = fileName });
        Assert.True(result.Success, result.Error);
        var reopened = Assert.Single(CatalogImportTests.Extract(result.Payload!));
        Assert.True(bool.Parse(reopened.Properties["CapturePaused"]!.ToString()!));
        Assert.Equal("street-1", reopened.Properties["SkyCD.Capture.SourceId"]?.ToString());
    }

    [Fact]
    public async Task ExistingJsonCatalog_CanBeOpenedWithNativeExtension()
    {
        using var workspace = new TestWorkspace();
        var original = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", "catalog-v1.json");
        var migrated = workspace.GetPath("catalog.skycd");
        File.Copy(original, migrated);

        var manager = new FileFormatManager(CreateProviders());
        Assert.DoesNotContain(manager.GetCatalogSaveFormats(), format => format.Extensions.Contains(".json"));
        Assert.Throws<UnsupportedFileFormatException>(() => manager.GetReaderFor(original, null));
        await new CatalogLoadService(manager).LoadAsync(migrated, (payload, _) =>
        {
            Assert.NotEmpty(CatalogImportTests.Extract(payload!));
            return true;
        }, new Progress<int>());
        Assert.Equal(await File.ReadAllBytesAsync(original), await File.ReadAllBytesAsync(migrated));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConvertJsonThroughAscd_PreservesItemProperties(bool convertBackToJson)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var folder = new CatalogDocument { Id = "capture", Name = "Street", Type = CatalogDocumentType.Folder };
        folder.Properties["CapturePaused"] = true;
        folder.Properties["SkyCD.Capture.SourceId"] = "street & 1";
        var sourcePath = workspace.GetPath("source.skycd");
        Assert.True(await new CatalogSaveService(manager).SaveAsync(sourcePath, [folder], [], _ => Task.FromResult(true)));

        async Task<object> ReadAsync(string path)
        {
            await using var source = File.OpenRead(path);
            var result = await manager.ReadAsync(new FileFormatReadRequest
            {
                FormatId = string.Empty,
                Source = source,
                FileName = Path.GetFileName(path)
            });
            Assert.True(result.Success, result.Error);
            return result.Payload!;
        }

        var ascdPath = workspace.GetPath("copy.ascd");
        await manager.WriteFileAsync("legacy-ascd", ascdPath, await ReadAsync(sourcePath));
        var payload = await ReadAsync(ascdPath);
        if (convertBackToJson)
        {
            var jsonPath = workspace.GetPath("reopened.skycd");
            await manager.WriteFileAsync("skycd-json", jsonPath, payload);
            payload = await ReadAsync(jsonPath);
        }

        var reopened = Assert.Single(CatalogImportTests.Extract(payload));
        Assert.True(Assert.IsType<bool>(reopened.Properties["CapturePaused"]));
        Assert.Equal("street & 1", reopened.Properties["SkyCD.Capture.SourceId"]);
    }

    [Theory]
    [InlineData("legacy-scd", "catalog-sample.scd", "catalog.scd")]
    [InlineData("legacy-cscd", "catalog-sample.cscd", "catalog.cscd")]
    [InlineData("legacy-ascd", "catalog-sample.ascd", "catalog.ascd")]
    [InlineData("skycd-json", "catalog-v1.json", "catalog.skycd")]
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
        Assert.Equal(format, manager.GetInstanceFor(fileName).SupportedFormat.FormatId);
        Assert.Equal(format, manager.ResolveFormatId(null, fileName, forWrite: false));
        await using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "FormatFixtures", fixture));
        var result = await manager.ReadAsync(new FileFormatReadRequest { FormatId = string.Empty, Source = source, FileName = fileName });
        Assert.True(result.Success, result.Error);
        var entries = CatalogImportTests.Extract(result.Payload!);
        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Name)));
        Assert.All(entries.Where(entry => entry.ParentId is not null), entry => Assert.Contains(entries, parent => parent.Id == entry.ParentId));
        CatalogImportTests.Persist(entries);

        if (format is "skycd-tar")
        {
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.Folder);
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.File && entry.Size > 0);
        }

        if (!manager.GetInstanceFor(fileName).SupportedFormat.CanWrite) return;
        await using var target = new MemoryStream();
        await manager.WriteAsync(new FileFormatWriteRequest { FormatId = string.Empty, Target = target, FileName = fileName, Payload = result.Payload! });
        target.Position = 0;
        var reread = await manager.ReadAsync(new FileFormatReadRequest { FormatId = string.Empty, Source = target, FileName = fileName });
        var roundTrip = CatalogImportTests.Extract(reread.Payload!);
        Assert.Equal(entries.Select(entry => entry.Name), roundTrip.Select(entry => entry.Name));
        Assert.Equal(entries.Select(entry => entry.Type), roundTrip.Select(entry => entry.Type));
        Assert.Equal(entries.Select(entry => entry.Size), roundTrip.Select(entry => entry.Size));
    }

    [Theory]
    [InlineData("skycd-html", "catalog.html")]
    [InlineData("skycd-md", "catalog.md")]
    [InlineData("skycd-json-export", "catalog.json")]
    [InlineData("skycd-toml", "catalog.toml")]
    [InlineData("skycd-xml", "catalog.xml")]
    [InlineData("skycd-yaml", "catalog.yaml")]
    [InlineData("skycd-yaml", "catalog.yml")]
    public async Task ExportOnlyFormats_StillExportAndRejectReading(string format, string name)
    {
        var manager = new FileFormatManager(CreateProviders());
        var payload = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "1", ["parentId"] = "", ["kind"] = "folder", ["name"] = "Root", ["sizeBytes"] = "0" },
            new() { ["nodeId"] = "2", ["parentId"] = "1", ["kind"] = "file", ["name"] = "Track.mp3", ["sizeBytes"] = "42" }
        };
        Assert.Equal(format, manager.ResolveFormatId(null, name, forWrite: true));
        await using var target = new MemoryStream();
        var write = await manager.WriteAsync(new FileFormatWriteRequest { FormatId = format, Target = target, FileName = name, Payload = payload });
        Assert.True(write.Success, write.Error);
        var text = System.Text.Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("Root", text);
        Assert.Contains("Track.mp3", text);
        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() => manager.ReadAsync(new FileFormatReadRequest { FormatId = string.Empty, Source = target, FileName = name }));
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
        var service = new CatalogLoadService(new FileFormatManager(CreateProviders().Where(format =>
            format.SupportedFormat.FormatId.StartsWith("skycd-", StringComparison.Ordinal))));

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
        await using var source = File.OpenRead(fixturePath);
        Assert.Equal("wincatalog-csv", manager.GetInstanceFor(fixture, source).SupportedFormat.FormatId);
        source.Position = 0;
        var result = await manager.ReadAsync(new FileFormatReadRequest { FormatId = string.Empty, Source = source, FileName = fixture });
        Assert.True(result.Success, result.Error);
        var entries = CatalogImportTests.Extract(result.Payload!);
        Assert.NotEmpty(entries);
        CatalogImportTests.Persist(entries);
    }

    private static IFileFormatPluginCapability[] CreateProviders() =>
    [
        new SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyScdPlugin(),
        new SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyCscdPlugin(),
        new SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyAscdPlugin(),
        new SkyCD.Plugin.FileFormat.Json.JsonCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Json.JsonCatalogExportPlugin(),
        new SkyCD.Plugin.FileFormat.Csv.CsvCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.WinCatalog.Csv.WinCatalogCsvPlugin(),
        new SkyCD.Plugin.FileFormat.Katalog.CsvIdx.KatalogCsvIdxPlugin(),
        new SkyCD.Plugin.FileFormat.Xml.XmlCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Yaml.YamlCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Toml.TomlCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.M3u.M3uCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.Pls.PlsCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Playlist.Xspf.XspfCatalogPlugin(),
        new SkyCD.Plugin.FileFormat.Tar.TarArchiveIndexPlugin(),
        new SkyCD.Plugin.FileFormat.Html.Export.HtmlCatalogExportPlugin(),
        new SkyCD.Plugin.FileFormat.Markdown.Export.MarkdownCatalogExportPlugin()
    ];
}

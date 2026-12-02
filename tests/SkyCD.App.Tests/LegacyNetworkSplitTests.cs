using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyNetworkSplitTests
{
    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAndSplitWarnBeforeWritingAndReopenNetworkFoldersWithTheirChildren(
        string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        const string directUrl = "https://example.test/direct";
        CatalogDocument[] documents =
        [
            new() { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder, Size = 999 },
            new() { Id = "001", Name = "Ordinary", Type = CatalogDocumentType.Folder, Size = 123 },
            new() { Id = "002", Name = "local.txt", ParentId = "001", Size = 12 },
            new() { Id = "003", Name = "Server", Type = CatalogDocumentType.NetworkFolder, Size = 41 },
            new() { Id = "004", Name = "remote.txt", ParentId = "003", Type = CatalogDocumentType.NetworkResource, Size = 41 },
            new() { Id = "005", Name = directUrl, Type = CatalogDocumentType.NetworkResource, Size = 16 },
            new() { Id = "006", Name = "Empty", Type = CatalogDocumentType.Folder }
        ];
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("catalog"));
        var repositories = new RepositoryManager(database);
        var source = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        foreach (var document in documents)
        {
            source.Save(document.Id, document);
        }
        var expectedSource = documents.OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(Describe).ToArray();
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        var save = new CatalogSaveService(formats);
        var savePath = workspace.CreateFile("saved" + extension, "existing output");
        var saveConfirmations = 0;
        Task<bool> ConfirmSave(CatalogSavePreview preview, bool accept)
        {
            saveConfirmations++;
            AssertWarnings(preview.Items, formatId != "legacy-cscd");
            return Task.FromResult(accept);
        }

        Assert.False(await save.SaveAsync(savePath, documents, [], preview => ConfirmSave(preview, false),
            selectedFormatId: formatId));
        Assert.Equal("existing output", await File.ReadAllTextAsync(savePath));
        Assert.True(await save.SaveAsync(savePath, documents, [], preview => ConfirmSave(preview, true),
            selectedFormatId: formatId));
        Assert.Equal(2, saveConfirmations);
        AssertReopened(await ReopenAsync(formats, savePath));

        var state = new OpenCatalogState();
        state.Attach(source);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
        var entries = (await new CatalogApiAdapter(state).GetEntriesAsync()).OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
        var planner = new SplitPlanner(host);
        var request = new SplitRequest
        {
            FormatId = formatId,
            SourceName = "catalog",
            OutputFolder = workspace.GetPath("parts"),
            FileNamePattern = "part {n}" + extension,
            MaxEntriesPerPart = 2
        };
        var splitConfirmations = 0;
        Task<bool> ConfirmSplit(SplitDataLossPreview preview, bool accept)
        {
            splitConfirmations++;
            AssertWarnings(preview.FormatLosses, includesLibrary: false);
            return Task.FromResult(accept);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            planner.SplitAsync(entries, request, preview => ConfirmSplit(preview, false)));
        Assert.False(Directory.Exists(request.OutputFolder));
        var result = await planner.SplitAsync(entries, request, preview => ConfirmSplit(preview, true));
        Assert.Equal(2, splitConfirmations);
        Assert.Equal(3, result.Parts.Count);
        var parts = await Task.WhenAll(result.Parts.Select(part => ReopenAsync(formats, part.Path)));
        AssertReopened(parts.SelectMany(part => part).ToArray());
        source.InvalidateSnapshot();
        Assert.Equal(expectedSource, source.GetAll().OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(Describe));

        void AssertReopened(IReadOnlyList<CatalogDocument> reopened)
        {
            var server = Assert.Single(reopened, entry => entry.Name == "Server");
            Assert.Equal(CatalogDocumentType.Folder, server.Type);
            Assert.Equal(0L, server.Size);
            var remote = Assert.Single(reopened, entry => entry.Name == "remote.txt");
            Assert.Equal(CatalogDocumentType.File, remote.Type);
            Assert.Equal(server.Id, remote.ParentId);
            Assert.Equal(41L, remote.Size);
            var ordinary = Assert.Single(reopened, entry => entry.Name == "Ordinary");
            Assert.Equal(0L, ordinary.Size);
            var local = Assert.Single(reopened, entry => entry.Name == "local.txt");
            Assert.Equal(ordinary.Id, local.ParentId);
            Assert.Equal(12L, local.Size);
            var direct = Assert.Single(reopened, entry => entry.Name == directUrl);
            Assert.Equal(CatalogDocumentType.NetworkResource, direct.Type);
            Assert.Equal(16L, direct.Size);
        }
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveLeavesAnAbsoluteHttpsFolderPathUnchanged(string formatId, string extension)
    {
        const string url = "https://example.test/branch";
        using var workspace = new TestWorkspace();
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        var path = workspace.GetPath("catalog" + extension);
        CatalogDocument[] entries =
        [
            new() { Id = "folder", Name = url, Type = CatalogDocumentType.NetworkFolder, Size = 24 },
            new() { Id = "file", Name = "remote.txt", ParentId = "folder", Type = CatalogDocumentType.NetworkResource, Size = 24 }
        ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(path, entries, [],
            _ => Task.FromResult(true), selectedFormatId: formatId));

        var reopened = await ReopenAsync(formats, path);
        var urlEntry = Assert.Single(reopened, entry => entry.Name == url);
        Assert.Equal(CatalogDocumentType.NetworkResource, urlEntry.Type);
        Assert.Equal(0L, urlEntry.Size);
        var remote = Assert.Single(reopened, entry => entry.Name.EndsWith("remote.txt", StringComparison.Ordinal));
        Assert.Equal(CatalogDocumentType.NetworkResource, remote.Type);
        Assert.Equal(24L, remote.Size);
    }

    private static void AssertWarnings(IReadOnlyList<FileFormatDataLossItem> warnings, bool includesLibrary)
    {
        var kinds = Assert.Single(warnings, item => item.Name == "Network entry kinds cannot be reliably retained");
        Assert.Equal(3, kinds.AffectedCount);
        Assert.Contains("Server", kinds.Sample);
        var sizes = Assert.Single(warnings, item => item.Name == "Stored folder sizes");
        Assert.Equal(includesLibrary ? 3 : 2, sizes.AffectedCount);
        Assert.Contains(includesLibrary ? "Library" : "Ordinary", sizes.Sample);
    }

    private static (string Id, string Name, string? ParentId, CatalogDocumentType Type, long Size)
        Describe(CatalogDocument document) => (document.Id, document.Name, document.ParentId, document.Type, document.Size);

    private static Task<IReadOnlyList<CatalogDocument>> ReopenAsync(FileFormatManager formats, string path) =>
        new CatalogLoadService(formats).LoadAsync(path, (payload, _) => CatalogImportTests.Extract(payload!),
            new Progress<int>());
}

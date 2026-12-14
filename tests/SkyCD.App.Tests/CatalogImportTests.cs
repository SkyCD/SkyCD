using System.Text.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Couchbase;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.App.Views;
using SkyCD.Couchbase.Mapping;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Menu;
using Xunit;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.TestSupport;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class CatalogImportTests
{
    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-cscd")]
    public async Task LegacyTextImportPreservesCaseDistinctPaths(string formatId)
    {
        CatalogRecord[] records =
        [
            new("upper", "Folder", CatalogRecordKind.Folder),
            new("upper-file", "z.txt", CatalogRecordKind.File) { ParentId = "upper", Size = 1 },
            new("lower", "folder", CatalogRecordKind.Folder),
            new("lower-file", "a.txt", CatalogRecordKind.File) { ParentId = "lower", Size = 1 }
        ];
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath(formatId == "legacy-cscd" ? "catalog.cscd" : "catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        await formats.GetWriterForFormat(formatId).WriteAsync(path, records.ToAsyncEnumerable());
        var catalog = await CatalogFileImport.ReadAsync(formats.ReadCatalog(path, formatId), CancellationToken.None);

        var documents = CatalogImport.ExtractCatalogEntriesForFormat(catalog, formatId, () => { });

        var upper = Assert.Single(documents, entry => entry.Name == "Folder");
        var lower = Assert.Single(documents, entry => entry.Name == "folder");
        Assert.NotEqual(upper.Id, lower.Id);
        Assert.Equal(upper.Id, Assert.Single(documents, entry => entry.Name == "z.txt").ParentId);
        Assert.Equal(lower.Id, Assert.Single(documents, entry => entry.Name == "a.txt").ParentId);

        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        Assert.Contains(viewModel.TreeNodes, node => node.Key == upper.Id);
        Assert.Contains(viewModel.TreeNodes, node => node.Key == lower.Id);
    }

    [Theory]
    [InlineData("Properties")]
    [InlineData("properties")]
    public void StructuredProviderRowsAcceptPropertyWrapperCasing(string wrapper)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = "entry",
            ["name"] = "report.txt",
            [wrapper] = new Dictionary<string, object?> { ["Source"] = "value" }
        };
        var imported = Assert.Single(Extract(new[] { row }));

        Assert.Equal("value", imported.Properties["Source"]);
    }

    [Theory]
    [InlineData("legacy-ascd", ".ascd")]
    public async Task StructuredWriterReopensWhitespaceOnlyFolderAndFileIntoFreshCatalog(
        string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", workspace.GetPath("source"));
        var repositories = new RepositoryManager(sourceManager);
        var source = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var folder = new CatalogDocument { Id = "folder", Name = " ", Type = CatalogDocumentType.Folder };
        var file = new CatalogDocument { Id = "file", Name = "\t", ParentId = folder.Id, Size = 24 };
        source.Save(folder.Id, folder);
        source.Save(file.Id, file);

        var formats = new FileFormatManager([new JsonCatalogPlugin(new TestTranslationRegistry()), LegacyAscdReaderFixture.CreateReader()]);
        var state = new OpenCatalogState();
        state.Attach(source);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
        var entries = await new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception).ForPlugin("writer-test").ReadDocumentsAsync().ToArrayAsync();
        var path = workspace.GetPath("catalog-part" + extension);
        var writer = host.FileFormats.GetWriter(formatId);
        Assert.Empty(await writer.AssessDataLossAsync(Path.GetFileName(path), entries.ToAsyncEnumerable()));
        await writer.WriteAsync(path, entries.ToAsyncEnumerable());

        var opened = await new CatalogLoadService(formats).LoadAsync(path,
            (payload, _) => Extract(payload!), new Progress<int>(_ => { }));

        Assert.Equal(2, opened.Count);
        var restoredFolder = Assert.Single(opened, entry => entry.Id == folder.Id);
        var restoredFile = Assert.Single(opened, entry => entry.Id == file.Id);
        Assert.Equal(" ", restoredFolder.Name);
        Assert.Equal("\t", restoredFile.Name);
        Assert.Equal(restoredFolder.Id, restoredFile.ParentId);
        Persist(opened);
    }

    [Fact]
    public void CancelledFileImportRollsBackAfterWritingAndKeepsTheOriginalSnapshot()
    {
        using var workspace = new SkyCD.TestSupport.TestWorkspace();
        using var manager = new DatabaseManager();
        using var database = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        catalog.Save("original", new CatalogDocument { Id = "original", Name = "Original" });
        Assert.Equal("original", Assert.Single(catalog.GetAll()).Id);
        using var cancellation = new CancellationTokenSource();
        using var input = JsonDocument.Parse("""
            { "nodes": [{ "id": "replacement", "name": "Replacement", "type": "File" }] }
            """);
        var committed = false;

        Assert.ThrowsAny<OperationCanceledException>(() => CatalogImport.ReplaceContents(
            repositories, input.RootElement, "skycd-json", () => { },
            new InlineProgress(value =>
            {
                if (value == 90)
                {
                    cancellation.Cancel();
                }
            }), cancellation.Token, afterCommit: () => committed = true));

        Assert.False(committed);
        Assert.Equal("original", Assert.Single(catalog.GetAll()).Id);
        Assert.Null(catalog.Get("replacement"));
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public void RowImportStillSkipsEmptyMissingAndNullNames()
    {
        var documents = Extract(new List<Dictionary<string, object?>>
        {
            new() { ["id"] = "missing" },
            new() { ["id"] = "null", ["name"] = null },
            new() { ["id"] = "empty", ["name"] = string.Empty },
            new() { ["id"] = "named", ["name"] = "report" }
        });

        Assert.Equal("named", Assert.Single(documents).Id);
    }

    internal static Task WriteExportedJsonAsync(string path, IReadOnlyList<CatalogDocument> documents) =>
        new CatalogSaveService(new FileFormatManager([new JsonCatalogPlugin(new TestTranslationRegistry())]))
            .ExportAsync(path, "skycd-json", documents, []);

    private static async Task<IReadOnlyList<CatalogDocument>> ReadLegacyAsync(string path)
    {
        const string formatId = "legacy-scd";
        var manager = new FileFormatManager([new LegacyScdPlugin()]);
        var payload = await CatalogFileImport.ReadAsync(manager.ReadCatalog(path, formatId), System.Threading.CancellationToken.None);
        return CatalogImport.ExtractCatalogEntriesForFormat(payload, formatId, () => { });
    }

    [Theory]
    [InlineData("binary-sample.scd")]
    [InlineData("text-sample.scd")]
    public async Task Import_PersistsLegacyTrees(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
        var documents = await ReadLegacyAsync(path);
        Assert.Equal(4, documents.Count);
        Assert.Equal(CatalogDocumentType.Media, documents.Single(entry => entry.Name == "[Disk]").Type);
        Assert.Null(documents.Single(entry => entry.Name == "[Disk]").ParentId);
        Assert.Equal(CatalogDocumentType.Folder, documents.Single(entry => entry.Name == "Empty").Type);
        var folder = documents.Single(entry => entry.Name == "Folder [2023]");
        var leaf = documents.Single(entry => entry.Name == "Readme.txt");
        Assert.Equal(folder.Id, leaf.ParentId);
        Assert.Equal(1536L, leaf.Size);
        Assert.Equal(CatalogDocumentType.File, leaf.Type);
        Persist(documents);
    }

    [Fact]
    public void PathOnlyPluginRecordsAreRejectedInsteadOfInventingParents()
    {
        CatalogRecord[] records =
        [
            new("", "", CatalogRecordKind.Folder) { Path = @"Library\" },
            new("", "", CatalogRecordKind.File) { Path = @"Library\Readme.txt", Size = 12 },
            new("", "", CatalogRecordKind.Folder) { Path = @"Other\" }
        ];
        var payload = new CatalogFileImport(records, new Dictionary<string, JsonElement>());

        Assert.Throws<InvalidCatalogPayloadException>(() =>
            CatalogImport.ExtractCatalogEntriesForFormat(payload, "legacy-cscd", () => { }));
        Assert.Throws<InvalidCatalogPayloadException>(() => CatalogImport.ExtractCatalogEntries(payload));
    }

    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-cscd")]
    [InlineData("legacy-scd-binary")]
    public void StructuredLegacyRecordsKeepTheirOwnRootsAndParents(string formatId)
    {
        CatalogRecord[] records =
        [
            new("library", "Library", CatalogRecordKind.Folder) { Path = @"Library\" },
            new("child", "x.txt", CatalogRecordKind.File) { ParentId = "library", Path = @"Library\x.txt", Size = 12 },
            new("other", "Other", CatalogRecordKind.Folder) { Path = @"Other\" }
        ];
        var payload = new CatalogFileImport(records, new Dictionary<string, JsonElement>());

        var documents = CatalogImport.ExtractCatalogEntriesForFormat(payload, formatId, () => { });

        Assert.Equal(3, documents.Count);
        Assert.Null(Assert.Single(documents, entry => entry.Id == "library").ParentId);
        Assert.Null(Assert.Single(documents, entry => entry.Id == "other").ParentId);
        var child = Assert.Single(documents, entry => entry.Id == "child");
        Assert.Equal("library", child.ParentId);
        Assert.Equal(12, child.Size);
    }

    [Theory]
    [InlineData("example-format")]
    [InlineData("legacy-ascd")]
    [InlineData("skycd-json")]
    public void StructuredPluginRecordsKeepParentsEvenWhenPathsSuggestAnotherTree(string formatId)
    {
        CatalogRecord[] records =
        [
            new("library", "Library", CatalogRecordKind.Folder) { Path = @"unrelated\library" },
            new("other", "Other", CatalogRecordKind.Folder) { Path = @"unrelated\other" },
            new("-1", "Real folder", CatalogRecordKind.Folder) { Path = @"unrelated\real" },
            new("child", "x.txt", CatalogRecordKind.File)
                { ParentId = "library", Path = @"unrelated\other\x.txt", Size = 12 },
            new("another-child", "y.txt", CatalogRecordKind.File) { ParentId = "-1", Path = @"unrelated\y.txt" }
        ];
        var payload = new CatalogFileImport(records, new Dictionary<string, JsonElement>());

        var documents = CatalogImport.ExtractCatalogEntriesForFormat(payload, formatId, () => { });

        Assert.Equal(5, documents.Count);
        Assert.Null(Assert.Single(documents, entry => entry.Id == "library").ParentId);
        Assert.Null(Assert.Single(documents, entry => entry.Id == "other").ParentId);
        var child = Assert.Single(documents, entry => entry.Id == "child");
        Assert.Equal("library", child.ParentId);
        Assert.Equal(12, child.Size);
        Assert.Equal("-1", Assert.Single(documents, entry => entry.Id == "another-child").ParentId);
    }

    [Fact]
    public void FormatAgnosticImportKeepsStructuredRootKindsAndParents()
    {
        CatalogRecord[] records =
        [
            new("media", "[1MB]", CatalogRecordKind.Media) { Path = "[1MB]" },
            new("folder", "[2MB]", CatalogRecordKind.Folder) { ParentId = "media", Path = @"[1MB]\[2MB]" },
            new("file", "note.txt", CatalogRecordKind.File) { ParentId = "folder", Path = @"[1MB]\[2MB]\note.txt", Size = 24 }
        ];
        var payload = new CatalogFileImport(records, new Dictionary<string, JsonElement>());

        var documents = Extract(payload);

        var media = Assert.Single(documents, entry => entry.Id == "media");
        Assert.Null(media.ParentId);
        Assert.Equal(CatalogDocumentType.Media, media.Type);
        Assert.Equal("media", Assert.Single(documents, entry => entry.Id == "folder").ParentId);
        Assert.Equal("folder", Assert.Single(documents, entry => entry.Id == "file").ParentId);
    }

    [Fact]
    public async Task LegacyImportPreservesCaseSensitiveHttpsPathsUnderOneHost()
    {
        const string catalog = """
                               https://example.com/Archive/Report.pdf
                               https://example.com/archive/report.pdf
                               https://example.com/archive/summary.pdf
                               https://EXAMPLE.COM/archive/summary.pdf
                               """;
        using var workspace = new TestWorkspace();
        var documents = await ReadLegacyAsync(workspace.CreateFile("legacy.scd", catalog));
        var host = Assert.Single(documents, entry => entry.Type == CatalogDocumentType.NetworkFolder);
        Assert.Equal("example.com", host.Name);
        Assert.Null(host.ParentId);
        var resources = documents.Where(entry => entry.Type == CatalogDocumentType.NetworkResource).ToArray();
        Assert.Equal(3, resources.Length);
        Assert.All(resources, entry => Assert.Equal(host.Id, entry.ParentId));
        Assert.Contains(resources, entry => entry.Name == "https://example.com/Archive/Report.pdf");
        Assert.Contains(resources, entry => entry.Name == "https://example.com/archive/report.pdf");
        Assert.Contains(resources, entry => entry.Name.EndsWith("/archive/summary.pdf", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_JsonConversionPreservesLegacyPathEntries()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", "text-sample.scd");
        var target = workspace.GetPath("converted.json");
        var legacy = await ReadLegacyAsync(source);
        await WriteExportedJsonAsync(target, legacy);
        await using var converted = File.OpenRead(target);
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(converted);

        Assert.Equal(
            legacy.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)),
            Extract(payload).Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)));
    }

    [Fact]
    public void Import_PersistsLongUnicodePathsAndUrlsWithStableDistinctIds()
    {
        var segment = new string('字', 300);
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = $"[Disk]\\{segment}\\{segment}\\File.txt", SizeBytes = 123 });
        catalog.Entries.Add(new LegacyScdEntry { Path = $"[Disk]\\{segment}\\{segment}\\Other.txt", SizeBytes = 456 });
        catalog.Entries.Add(new LegacyScdEntry { Path = "https://example.com/" + segment, SizeBytes = 789 });
        var documents = Extract(catalog);
        var host = Assert.Single(documents, entry => entry.Type == CatalogDocumentType.NetworkFolder);
        Assert.Null(host.ParentId);
        Assert.Equal(GeneratedRootId("example.com"), host.Id);
        Assert.Equal(documents.Count, documents.Select(entry => entry.Id).Distinct().Count());
        Assert.All(documents, entry => Assert.InRange(Encoding.UTF8.GetByteCount(entry.Id), 1, 240));
        Assert.Equal(documents.Select(entry => entry.Id), Extract(catalog).Select(entry => entry.Id));
        Assert.All(documents.Where(entry => entry.ParentId is not null), entry => Assert.Contains(documents, parent => parent.Id == entry.ParentId));
        Persist(documents);
    }

    [Fact]
    public void Import_RejectsUnsupportedPayloadAndAcceptsEmptyCatalog()
    {
        var error = Assert.Throws<TargetInvocationException>(() => Extract(new object()));
        Assert.IsAssignableFrom<InvalidOperationException>(error.InnerException);
        Assert.Contains("unsupported catalog payload", error.InnerException!.Message);
        Assert.Empty(Extract(new LegacyScdCatalog()));
    }

    [Fact]
    public void PathBearingImportDoesNotInventLibraryRecord()
    {
        using var json = JsonDocument.Parse("""
            { "nodes": [
              { "id": "folder", "name": "Disk", "kind": "folder", "fullPath": "Disk", "properties": {} },
              { "id": "file", "name": "note.txt", "kind": "file", "fullPath": "Disk/note.txt", "properties": {} }
            ] }
            """);

        var documents = Extract(json.RootElement);

        Assert.DoesNotContain(documents, entry => entry.Name == "Library");
        var disk = Assert.Single(documents, entry => entry.Name == "Disk");
        Assert.Null(disk.ParentId);
        Assert.Equal(GeneratedRootId("disk"), disk.Id);
        Assert.Equal(disk.Id, Assert.Single(documents, entry => entry.Name == "note.txt").ParentId);
    }

    private static string GeneratedRootId(string normalizedName) =>
        "import-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("/" + normalizedName)));

    [Fact]
    public void Import_PreservesJsonNodeHierarchy()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            {"nodes":[
              {"nodeId":"root","parentId":null,"kind":"folder","name":"Root","sizeBytes":0},
              {"nodeId":"child","parentId":"root","kind":"file","name":"File.txt","sizeBytes":42}
            ]}
            """);
        var entries = Extract(json.RootElement);
        Assert.Equal(2, entries.Count);
        Assert.Null(entries[0].ParentId);
        Assert.Equal(entries[0].Id, entries[1].ParentId);
        Assert.Equal(CatalogDocumentType.File, entries[1].Type);
        Assert.Equal(42L, entries[1].Size);
        Persist(entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"childrenCount\":0")]
    [InlineData(",\"childrenCount\":99")]
    public void Import_ArchiveCanNavigateItsIndexedChildren(string countField)
    {
        using var json = System.Text.Json.JsonDocument.Parse($$"""
            [
              {"id":"archive","kind":"file","name":"Bundle.zip","sizeBytes":200,"contentsState":"Incomplete"{{countField}}},
              {"id":"folder","parentId":"archive","kind":"folder","name":"Nested"},
              {"id":"leaf","parentId":"folder","kind":"file","name":"Leaf.txt","sizeBytes":500},
              {"id":"unscanned","kind":"file","name":"Unscanned.zip","sizeBytes":42,"childrenCount":12,"contentsState":"NotScanned"}
            ]
            """);

        var entries = Extract(json.RootElement);
        var archive = Assert.Single(entries, entry => entry.Id == "archive");
        Assert.Equal(1L, archive.ChildrenCount);
        Assert.Equal(200L, archive.Size);
        Assert.Equal(CatalogContentsState.Incomplete, archive.ContentsState);
        var unscanned = Assert.Single(entries, entry => entry.Id == "unscanned");
        Assert.Equal(0L, unscanned.ChildrenCount);
        Assert.Equal(CatalogContentsState.NotScanned, unscanned.ContentsState);

        Persist(entries);
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(entries);
        var archiveNode = Assert.Single(viewModel.TreeNodes);
        Assert.Equal(archive.Id, archiveNode.Key);
        viewModel.SelectedTreeNode = archiveNode;
        Assert.Contains(viewModel.BrowserItems, entry => entry.Id == "folder");
    }

    [Fact]
    public void Import_ArchiveCountsOnlyAcceptedNonSelfChildLinks()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            [
              {"id":"archive","kind":"file","name":"Bundle.zip","childrenCount":7},
              {"parentId":"archive","kind":"file","name":"Generated.txt"},
              {"id":"whitespace","parentId":"archive","kind":"file","name":" "},
              {"id":"discarded","parentId":"archive","kind":"file","name":""},
              {"id":"orphan","parentId":"discarded","kind":"file","name":"Orphan.txt"},
              {"id":"self","parentId":"self","kind":"file","name":"Self.zip","childrenCount":3}
            ]
            """);

        var entries = Extract(json.RootElement);

        Assert.Equal(5, entries.Count);
        Assert.Equal(2L, Assert.Single(entries, entry => entry.Id == "archive").ChildrenCount);
        Assert.Equal(" ", Assert.Single(entries, entry => entry.Id == "whitespace").Name);
        var generated = Assert.Single(entries, entry => entry.Name == "Generated.txt");
        Assert.StartsWith("doc-", generated.Id, StringComparison.Ordinal);
        Assert.Equal("archive", generated.ParentId);
        Assert.Equal(0L, Assert.Single(entries, entry => entry.Id == "self").ChildrenCount);
        Assert.DoesNotContain(entries, entry => entry.Id == "discarded");
    }

    [Fact]
    public void Import_StillRejectsDuplicateExplicitIdsWhenOneRowIsDiscarded()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            [
              {"id":"same","name":""},
              {"id":"same","name":"Named.txt"}
            ]
            """);

        var exception = Assert.Throws<TargetInvocationException>(() => Extract(json.RootElement));
        Assert.IsType<DuplicateCatalogEntryIdException>(exception.InnerException);
    }

    internal static IReadOnlyList<CatalogDocument> Extract(object payload)
    {
        var method = typeof(CatalogImport).GetMethod("ExtractCatalogEntries", BindingFlags.NonPublic | BindingFlags.Static)!;
        return Assert.IsAssignableFrom<IReadOnlyList<CatalogDocument>>(method.Invoke(null, [payload]));
    }

    [Fact]
    public void Import_DuplicateFolderTitlesNavigateByIdWithinTheirParent()
    {
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk A]\disk1", IsDirectory = true });
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk B]\disk1", IsDirectory = true });
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk C]\DISK1", IsDirectory = true });
        var documents = Extract(catalog);
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        foreach (var folder in documents.Where(entry => entry.Name.Equals("disk1", StringComparison.OrdinalIgnoreCase)))
        {
            var diskNode = vm.TreeNodes.Single(node => node.Key == folder.ParentId);
            vm.SelectedTreeNode = diskNode;
            vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == folder.Id);
            vm.NavigateToFolderCommand.Execute(null);
            Assert.Equal(folder.Id, vm.SelectedTreeNode!.Key);
        }
        Persist(documents);
    }

    [Fact]
    public void ClosedImportedCatalog_DoesNotQueryDisposedDatabaseOnCultureChange()
    {
        var original = LocalizationService.Current.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        MainWindowViewModel? retained = null;
        var documents = new[]
        {
            new CatalogDocument { Id = "root", Name = "Root", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "child", ParentId = "root", Name = "File", Type = CatalogDocumentType.File }
        };
        Persist(documents, vm => retained = vm);
        Assert.NotNull(retained);
        retained.StatusText = "Closed catalog";
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(original.Name == "lt" ? "en" : "lt"));
            Assert.Equal("Closed catalog", retained.StatusText);
            retained.Dispose(); // Disposal is safe when called more than once.
            retained.RefreshLocalization();
            Assert.Equal("Closed catalog", retained.StatusText);
        }
        finally
        {
            LocalizationService.Current.SetCulture(original);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
            GC.KeepAlive(retained);
        }
    }

    internal static void Persist(IReadOnlyList<CatalogDocument> documents, Action<MainWindowViewModel>? verify = null)
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.Root;
        using var database = new Database("catalog", new DatabaseConfiguration { Directory = directory });
        var collection = database.GetDefaultCollection();
        foreach (var entry in documents)
        {
            using var document = entry.ToMutableDocument(entry.Id);
            collection.Save(document);
        }
        foreach (var entry in documents)
        {
            using var saved = collection.GetDocument(entry.Id);
            var restored = saved.FromDocument<CatalogDocument>();
            Assert.NotNull(restored);
            Assert.Equal(entry.Name, restored.Name);
            Assert.Equal(entry.ParentId, restored.ParentId);
            Assert.Equal(entry.Size, restored.Size);
            Assert.Equal(entry.Type, restored.Type);
        }

        // Opening a catalog continues past persistence into tree construction.
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        var constructor = typeof(MainWindowViewModel).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(candidate => candidate.GetParameters().Length == 5);
        using var vm = Assert.IsType<MainWindowViewModel>(constructor.Invoke(
            [repository, new PropertyValueLocalizer(), new MenuExtensionManager(Array.Empty<IMenuPluginCapability>()), false, null]));
        if (documents.Any(entry => entry.ParentId is null && entry.Type != CatalogDocumentType.File))
            Assert.NotEmpty(vm.TreeNodes);
        verify?.Invoke(vm);
    }
    internal static async Task<JsonElement> ReadExportedJsonPayloadAsync(Stream source)
    {
        using var document = await JsonDocument.ParseAsync(source);
        return document.RootElement.GetProperty("payload").Clone();
    }
}

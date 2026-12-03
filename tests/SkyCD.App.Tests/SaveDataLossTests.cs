using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.FileFormat.Html.Export;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Markdown.Export;
using SkyCD.Plugin.FileFormat.PlainText.Export;
using SkyCD.Plugin.FileFormat.Playlist.M3u;
using SkyCD.Plugin.FileFormat.Playlist.Pls;
using SkyCD.Plugin.FileFormat.Playlist.Xspf;
using SkyCD.Plugin.FileFormat.Toml;
using SkyCD.Plugin.FileFormat.Xml;
using SkyCD.Plugin.FileFormat.Xml.Export;
using SkyCD.Plugin.FileFormat.Yaml;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class SaveDataLossTests
{
    private const string FileId = "file-1";
    private const string ParentId = "root-1";
    private const string SizeMarker = "12345";
    private const string StatusMarker = "status-marker";
    private const string PropertyKey = "custom-property";
    private const string PropertyMarker = "property-marker";

    [Theory]
    [InlineData("skycd-json", ".json", "", false)]
    [InlineData("legacy-scd", ".scd", "id|parentId|status|property:custom-property|property:Path", false)]
    [InlineData("legacy-cscd", ".cscd", "id|parentId|status|property:custom-property|property:Path", false)]
    [InlineData("legacy-ascd", ".ascd", "", false)]
    [InlineData("skycd-csv", ".csv", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-xml", ".xml", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-yaml", ".yaml", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-toml", ".toml", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-m3u", ".m3u",
        "id|parentId|kind|size|status|property:custom-property|property:Path", false)]
    [InlineData("skycd-pls", ".pls", "id|parentId|kind|status|property:custom-property|property:Path", false)]
    [InlineData("skycd-xspf", ".xspf",
        "id|parentId|kind|size|status|property:custom-property|property:Path", false)]
    [InlineData("skycd-html", ".html", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-md", ".md", "status|property:custom-property|property:Path", false)]
    [InlineData("skycd-txt-list", ".txt",
        "id|parentId|status|property:custom-property|property:Path", false)]
    [InlineData("skycd-xml-catalog", ".xml", "", false)]
    [InlineData("skycd-xml-list", ".xml", "id|parentId", false)]
    public async Task DeclaredLoss_MatchesWhatTheWriterActuallyDrops(string formatId, string extension,
        string expectedLostText, bool preservesCatalogScope)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var entries = BuildEntries();
        var scope = CatalogScope();
        var rows = BuildRows();

        var loss = manager.AssessDataLoss(formatId, "catalog" + extension, entries, scope);
        var lost = expectedLostText.Length == 0
            ? Array.Empty<string>()
            : expectedLostText.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var declared = loss
            .Where(item => item.Category == FileFormatDataLossCategories.Entries)
            .Select(item => item.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(lost.OrderBy(name => name, StringComparer.Ordinal), declared);

        if (preservesCatalogScope)
        {
            Assert.DoesNotContain(loss, item => item.Category == FileFormatDataLossCategories.Collections);
        }
        else
        {
            Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.Collections);
            Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.Loans);
        }

        var path = workspace.GetPath("catalog" + extension);

        await manager.WriteFileAsync(formatId, path, rows, catalogScopeItems: scope);
        var text = await ReadOutputAsync(formatId, path);
        Assert.Contains("Track.mp3", text);
        Assert.Contains("Root Folder", text);
        AssertField(text, FileId, !lost.Contains(FileFormatDataLossFields.Id));
        AssertField(text, ParentId, !lost.Contains(FileFormatDataLossFields.ParentId));
        var sizeMarker = formatId is "legacy-scd" or "legacy-cscd" ? "12.0556640" : SizeMarker;
        AssertField(text, sizeMarker, !lost.Contains(FileFormatDataLossFields.Size));
        AssertField(text, StatusMarker, !lost.Contains(FileFormatDataLossFields.Status));
        AssertField(text, PropertyKey, !lost.Contains(FileFormatDataLossFields.PropertyKeyPrefix + PropertyKey));
        AssertField(text, PropertyMarker,
            !lost.Contains(FileFormatDataLossFields.PropertyKeyPrefix + PropertyKey));
        if (preservesCatalogScope)
        {
            Assert.Contains("catalogScope", text);
        }
        else
        {
            Assert.DoesNotContain("Wishlist", text);
        }
    }

    [Fact]
    public async Task NativeJsonSaveWarnsAboutLocationDefinitionLoss()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.json");
        var service = new CatalogSaveService(new FileFormatManager([new JsonCatalogPlugin()]));
        var locations = new[] { new LocationDocument { Id = "shelf", Name = "Shelf A" } };
        var scope = CatalogScopeDataService.Collect([], [], [], [], locations, []);
        var entry = new CatalogDocument
        {
            Id = "disc",
            Name = "Disc",
            Type = CatalogDocumentType.Media,
            Properties = new PropertiesCollection { ["LocationId"] = "shelf" }
        };
        CatalogSavePreview? warning = null;

        var saved = await service.SaveAsync(target, [entry], scope, preview =>
        {
            warning = preview;
            return Task.FromResult(false);
        });

        Assert.False(saved);
        Assert.False(File.Exists(target));
        Assert.NotNull(warning);
        var lost = Assert.Single(warning.Items, item => item.Name == "locationDefinitions");
        Assert.Equal(1, lost.AffectedCount);
        Assert.Equal("Shelf A", lost.Sample);
    }

    [Fact]
    public async Task NativeJsonSaveAndReopenPreservesLocationDefinitionsAndAssignments()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.json");
        var manager = new FileFormatManager([new JsonCatalogPlugin()]);
        var service = new CatalogSaveService(manager);
        LocationDocument[] locations =
        [
            new() { Id = "shelf", Name = "Shelf A" },
            new()
            {
                Id = "archive", Name = "Archive", IsGeographic = true,
                Address = "Gedimino pr. 9", CountryCode = "LT", City = "Vilnius", Floor = "2", Unit = "B",
                Latitude = 54.6872, Longitude = 25.2797
            },
            new() { Id = "office", Name = "Office", IsGeographic = true, Address = "Kaunas, Lithuania" }
        ];
        CatalogDocument[] entries =
        [
            new()
            {
                Id = "disc", Name = "Disc", Type = CatalogDocumentType.Media,
                Properties = new PropertiesCollection { ["LocationId"] = "archive" }
            },
            new() { Id = "folder", Name = "Folder", ParentId = "disc", Type = CatalogDocumentType.Folder }
        ];
        var scope = CatalogScopeDataService.Collect([], [], [], [], locations, []);

        Assert.True(await service.SaveAsync(target, entries, scope, _ => Task.FromResult(false),
            locationDefinitions: locations));

        await using var stream = File.OpenRead(target);
        var read = await manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            FileName = "catalog.json",
            Source = stream
        });
        Assert.True(read.Success, read.Error);
        var definitions = Assert.IsAssignableFrom<IReadOnlyList<LocationDocument>>(
            CatalogLocationDefinitionRestoreService.Extract(read.Payload));
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var locationRepository = repositories.For<LocationDocument>();
        locationRepository.Save("stale", new LocationDocument { Id = "stale", Name = "Stale" });
        CatalogLocationDefinitionRestoreService.Replace(locationRepository, definitions);

        var catalogRepository = Assert.IsType<SkyCD.Documents.Repository.CatalogDocumentRepository>(
            repositories.For<CatalogDocument>());
        foreach (var entry in CatalogImportTests.Extract(read.Payload!))
        {
            catalogRepository.Save(entry.Id, entry);
        }

        var state = new OpenCatalogState();
        state.Attach(catalogRepository);
        using var api = new LocationApiAdapter(state);
        Assert.Equal(3, api.GetLocations().Count);
        Assert.Null(api.GetGeography("shelf"));
        Assert.Equal(new SkyCD.UI.Configuration.LocationGeography("Gedimino pr. 9", 54.6872, 25.2797)
        {
            CountryCode = "LT",
            City = "Vilnius",
            Floor = "2",
            Unit = "B"
        },
            api.GetGeography("archive"));
        Assert.Equal(new SkyCD.UI.Configuration.LocationGeography("Kaunas, Lithuania", null, null),
            api.GetGeography("office"));
        Assert.Equal("Archive", api.GetEffectiveLocationName("folder"));
        Assert.Equal(2, api.GetLocations().Single(item => item.Id == "archive").UsageCount);
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task LegacyTextSaveWarnsAboutMediaKindLoss(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        var service = new CatalogSaveService(manager);
        var target = workspace.GetPath("catalog" + extension);
        CatalogDocument[] documents =
        [
            new() { Id = "disc", Name = "Demo disc", Type = CatalogDocumentType.Media },
            new() { Id = "folder", Name = "Regular folder", Type = CatalogDocumentType.Folder },
            new() { Id = "file", ParentId = "folder", Name = "Track.mp3", Type = CatalogDocumentType.File, Size = 24 }
        ];
        CatalogSavePreview? warning = null;

        var saved = await service.SaveAsync(target, documents, [], preview =>
        {
            warning = preview;
            return Task.FromResult(true);
        });

        Assert.True(saved);
        Assert.NotNull(warning);
        var loss = Assert.Single(warning.Items, item => item.Category == FileFormatDataLossCategories.Entries
            && item.Name == FileFormatDataLossFields.Kind);
        Assert.Equal(1, loss.AffectedCount);
        Assert.Equal("Demo disc", loss.Sample);

        await using var source = File.OpenRead(target);
        var result = await manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = formatId,
            FileName = Path.GetFileName(target),
            Source = source
        });
        Assert.True(result.Success, result.Error);
        var disc = Assert.Single(CatalogImportTests.Extract(result.Payload!), entry => entry.Name == "Demo disc");
        Assert.Equal(CatalogDocumentType.Folder, disc.Type);
    }

    [Fact]
    public void LossLines_LocalizeEveryCategoryFieldAndLabel()
    {
        var keys = new[]
        {
            UiKeys.SaveDataLoss, UiKeys.SaveDataLossIntro, UiKeys.SaveDataLossSaveAnyway,
            UiKeys.SaveDataLossDoNotSave, UiKeys.DataLossItemLine, UiKeys.DataLossItemLineWithSample,
            UiKeys.DataLossCategoryEntries, UiKeys.DataLossCategoryCollections, UiKeys.DataLossCategoryStatuses,
            UiKeys.DataLossCategoryTags,
            UiKeys.DataLossTagDefinitions,
            UiKeys.DataLossCategoryLoans, UiKeys.DataLossCategoryBorrowers, UiKeys.DataLossCategoryScanExclusions,
            UiKeys.DataLossCategoryAiScanExclusions, UiKeys.DataLossFieldId, UiKeys.DataLossFieldParentId,
            UiKeys.DataLossFieldKind, UiKeys.DataLossFieldSize, UiKeys.DataLossFieldStatus,
            UiKeys.DataLossFieldContentsState,
            UiKeys.DataLossFieldProperties, UiKeys.DataLossFieldProperty, UiKeys.DataLossVirtualCollections,
            UiKeys.DataLossStatusDefinitions, UiKeys.DataLossScanRules, UiKeys.DataLossAiExclusions,
            UiKeys.DataLossActiveLoans, UiKeys.DataLossContacts
        };
        Assert.All(keys, key => Assert.NotEqual(key, LocalizationService.Current.Get(key)));

        var lines = CatalogDataLossText.BuildLines(
        [
            new(FileFormatDataLossCategories.Entries, "property:custom-property", 2, "One, Two"),
            new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.Size, 1, "Track.mp3"),
            new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.ContentsState, 2),
            new(FileFormatDataLossCategories.Collections, "virtualCollections", 3, "Favorites"),
            new("tags", "tagDefinitions", 2, "Favorites, Wishlist"),
            new(FileFormatDataLossCategories.Statuses, "statusDefinitions", 1),
            new(FileFormatDataLossCategories.Loans, "activeLoans", 1, "Alice"),
            new(FileFormatDataLossCategories.Borrowers, "contacts", 2),
            new(FileFormatDataLossCategories.ScanExclusions, "customRules", 1, "*.tmp"),
            new(FileFormatDataLossCategories.AiScanExclusions, "customMimeTypes", 1, "image/png")
        ]);

        Assert.Equal(10, lines.Count);
        Assert.Contains(lines, line => line.Contains(LocalizationService.Current.Get(UiKeys.DataLossFieldContentsState),
            StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("custom-property", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("One, Two", StringComparison.Ordinal));
        Assert.All(lines, line => Assert.DoesNotContain('_', line));
    }

    [Theory]
    [InlineData(CatalogContentsState.Known, false)]
    [InlineData(CatalogContentsState.NotScanned, true)]
    [InlineData(CatalogContentsState.Incomplete, true)]
    public async Task CsvSaveAs_ReportsOnlyNonDefaultScanStateAndKeepsExistingHeader(
        CatalogContentsState contentsState, bool expectedWarning)
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager([new CsvCatalogPlugin()]));
        var target = workspace.GetPath("catalog.csv");
        CatalogDocument[] documents =
        [
            new() { Id = "complete", Name = "Complete disc", Type = CatalogDocumentType.Media },
            new() { Id = "other", Name = "Other disc", Type = CatalogDocumentType.Media, ContentsState = contentsState }
        ];
        CatalogSavePreview? notice = null;

        var saved = await service.SaveAsync(target, documents, [], preview =>
        {
            notice = preview;
            return Task.FromResult(true);
        });

        Assert.True(saved);
        if (expectedWarning)
        {
            var item = Assert.Single(Assert.IsType<CatalogSavePreview>(notice).Items);
            Assert.Equal(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                FileFormatDataLossFields.ContentsState, 1, "Other disc"), item);
        }
        else
        {
            Assert.Null(notice);
        }

        Assert.Equal("NodeId,ParentId,Kind,Name,SizeBytes", File.ReadLines(target).First());
    }

    [Fact]
    public async Task DecliningConfirmation_DoesNotCreateOrTouchTheTarget()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.csv");

        var confirmed = false;
        var saved = await service.SaveAsync(target, BuildDocuments(), [], preview =>
        {
            confirmed = true;
            Assert.Equal("SkyCD CSV", preview.FormatDisplayName);
            Assert.NotEmpty(preview.Items);
            return Task.FromResult(false);
        });
        Assert.True(confirmed);
        Assert.False(saved);
        Assert.False(File.Exists(target));

        await File.WriteAllTextAsync(target, "original");
        saved = await service.SaveAsync(target, BuildDocuments(), [], _ => Task.FromResult(false));
        Assert.False(saved);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task OrdinarySaveWritesLossyFormatWithoutConfirmation()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.csv");

        var saved = await service.SaveAsync(target, BuildDocuments(), CatalogScope(), confirmLoss: null);

        Assert.True(saved);
        Assert.Contains("Track.mp3", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task EmptyCatalogAndLosslessFormat_SaveWithoutConfirmation()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.json");

        var confirmed = false;
        var saved = await service.SaveAsync(target, [], [], _ =>
        {
            confirmed = true;
            return Task.FromResult(false);
        });
        Assert.True(saved);
        Assert.False(confirmed);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task JsonSaveAsDecliningCatalogScopeLossDoesNotWrite()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.json");
        var scope = CatalogScope();
        var confirmed = false;

        var saved = await service.SaveAsync(target, BuildDocuments(), scope, preview =>
        {
            confirmed = true;
            Assert.Equal(scope, preview.Items);
            return Task.FromResult(false);
        });

        Assert.True(confirmed);
        Assert.False(saved);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task AcceptingConfirmation_WritesTheAssessedSnapshotAndScope()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.csv");

        var scope = CatalogScope();
        var preview = default(CatalogSavePreview);
        var saved = await service.SaveAsync(target, BuildDocuments(), scope, assessed =>
        {
            preview = assessed;
            return Task.FromResult(true);
        });
        Assert.True(saved);
        Assert.NotNull(preview);
        Assert.Contains(preview.Items, item => item.Category == FileFormatDataLossCategories.Loans);
        Assert.Contains(preview.Items, item => item.Category == FileFormatDataLossCategories.Entries);
        var text = await File.ReadAllTextAsync(target);
        Assert.Contains("Track.mp3", text);
        Assert.DoesNotContain(StatusMarker, text);
    }

    [Fact]
    public void PluginWithoutAssessmentContract_IsTreatedAsLosslessButStillReportsScope()
    {
        var manager = new FileFormatManager([new PlainThirdPartyPlugin()]);
        var scope = CatalogScope();
        var loss = manager.AssessDataLoss("third-party", "catalog.bin", BuildEntries(), scope);
        Assert.Equal(scope, loss);
    }

    [Fact]
    public void ScopePreservingPlugin_DropsHostScopeItemsFromTheAssessment()
    {
        var manager = new FileFormatManager([new ScopeAwarePlugin()]);
        var loss = manager.AssessDataLoss("scope-aware", "catalog.bin", BuildEntries(), CatalogScope());
        Assert.Empty(loss);
    }

    private static void AssertField(string text, string marker, bool expected) =>
        Assert.Equal(expected, text.Contains(marker, StringComparison.Ordinal));

    private static async Task<string> ReadOutputAsync(string formatId, string path)
    {
        if (formatId is "legacy-cscd" or "legacy-ascd")
        {
            await using var file = File.OpenRead(path);
            using var deflate = new DeflateStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(deflate);
            return await reader.ReadToEndAsync();
        }

        return await File.ReadAllTextAsync(path);
    }

    private static IReadOnlyList<FileFormatDataLossItem> CatalogScope() =>
    [
        new(FileFormatDataLossCategories.Collections, "virtualCollections", 2, "Favorites, Wishlist"),
        new(FileFormatDataLossCategories.Loans, "activeLoans", 1, "Alice")
    ];

    private static List<CatalogDocument> BuildDocuments() =>
    [
        new()
        {
            Id = ParentId,
            Name = "Root Folder",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music" }
        },
        new()
        {
            Id = FileId,
            ParentId = ParentId,
            Name = "Track.mp3",
            Type = CatalogDocumentType.File,
            Size = 12345,
            Status = StatusMarker,
            Properties = new PropertiesCollection
            {
                ["Path"] = @"C:\Music\Track.mp3",
                [PropertyKey] = PropertyMarker
            }
        }
    ];

    private static List<FileFormatDataLossEntry> BuildEntries() =>
        BuildDocuments().Select(document =>
        {
            var properties = document.Properties.ToDictionary(
                pair => pair.Key,
                pair => pair.Value?.ToString(),
                StringComparer.OrdinalIgnoreCase);
            return new FileFormatDataLossEntry(document.Id, document.ParentId, document.Name,
                document.Type.ToString(), document.Size, document.Status, properties);
        }).ToList();

    private static List<Dictionary<string, object?>> BuildRows() =>
        BuildDocuments().Select(document =>
        {
            var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in document.Properties)
            {
                properties[key] = value;
            }

            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["id"] = document.Id,
                ["nodeId"] = document.Id,
                ["parentId"] = document.ParentId,
                ["name"] = document.Name,
                ["type"] = document.Type.ToString(),
                ["kind"] = document.Type.ToString().ToLowerInvariant(),
                ["size"] = document.Size,
                ["sizeBytes"] = document.Size,
                ["childrenCount"] = document.ChildrenCount,
                ["contentsState"] = document.ContentsState.ToString(),
                ["status"] = document.Status,
                ["properties"] = properties,
                ["path"] = document.Properties.TryGetValue("Path", out var path) ? path : null
            };
        }).ToList();

    [Theory]
    [InlineData("legacy-ascd", ".ascd")]
    [InlineData("skycd-csv", ".csv")]
    [InlineData("skycd-toml", ".toml")]
    [InlineData("skycd-xml", ".xml")]
    [InlineData("skycd-yaml", ".yaml")]
    public async Task SplitPartCanReopenWhenItsParentWasWrittenToAnotherPart(string formatId, string extension)
    {
        var folder = new CatalogDocument { Id = "folder", Name = "Folder A", Type = CatalogDocumentType.Folder };
        var file = new CatalogDocument { Id = "file", ParentId = folder.Id, Name = "test.txt", Size = 24 };
        var all = new Dictionary<string, CatalogDocument> { [folder.Id] = folder, [file.Id] = file };
        var rows = CatalogSaveSnapshot.BuildStandaloneRows(formatId, [file], [CatalogApiAdapter.Project(file, all)]);
        var manager = new FileFormatManager(CreateProviders());
        var fileName = "part-2" + extension;
        using var buffer = new MemoryStream();

        await manager.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = formatId,
            FileName = fileName,
            Target = buffer,
            Payload = rows
        });
        buffer.Position = 0;
        var read = await manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = formatId,
            FileName = fileName,
            Source = buffer
        });

        var reopened = CatalogImportTests.Extract(read.Payload!);
        var entry = Assert.Single(reopened, document => document.Name == "test.txt");
        Assert.Equal(CatalogDocumentType.File, entry.Type);
        Assert.Equal(24, entry.Size);
        var byId = reopened.ToDictionary(document => document.Id, StringComparer.Ordinal);
        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        while (entry.ParentId is { Length: > 0 } parentId)
        {
            Assert.True(ancestors.Add(parentId), $"Loop while following parent ID {parentId}.");
            Assert.True(byId.TryGetValue(parentId, out entry!), $"Missing parent ID {parentId}.");
        }
    }

    private static IFileFormatPluginCapability[] CreateProviders() =>
    [
        new LegacyScdPlugin(),
        new LegacyCscdPlugin(),
        new LegacyAscdPlugin(),
        new JsonCatalogPlugin(),
        new CsvCatalogPlugin(),
        new XmlCatalogPlugin(),
        new YamlCatalogPlugin(),
        new TomlCatalogPlugin(),
        new M3uCatalogPlugin(),
        new PlsCatalogPlugin(),
        new XspfCatalogPlugin(),
        new HtmlCatalogExportPlugin(),
        new MarkdownCatalogExportPlugin(),
        new PlainTextListExportPlugin(),
        new XmlCatalogExportPlugin(),
        new XmlListExportPlugin()
    ];

    private sealed class PlainThirdPartyPlugin : IFileFormatPluginCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("third-party", "Third party", [".bin"], [], false, true);

        public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FileFormatReadResult { Success = false });

        public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FileFormatWriteResult { Success = true });
    }

    private sealed class ScopeAwarePlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("scope-aware", "Scope aware", [".bin"], [], false, true);

        public bool PreservesCatalogScope => true;

        public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
            FileFormatDataLossAssessment.Lossless;

        public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FileFormatReadResult { Success = false });

        public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FileFormatWriteResult { Success = true });
    }
}

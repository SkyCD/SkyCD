using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.SDK.Models;
using SkyCD.SDK.Services;
using SkyCD.Core.Catalog;
using SkyCD.App.Localization;
using SkyCD.SDK.Capabilities.Catalog;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.FileFormats;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.Csv.Export;
using SkyCD.Plugin.FileFormat.Html.Export;
#endif
using SkyCD.Plugin.Sample.CatalogFixture;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Markdown.Export;
using SkyCD.Plugin.FileFormat.PlainText.Export;
using SkyCD.Plugin.FileFormat.Playlist.M3u;
using SkyCD.Plugin.FileFormat.Playlist.Pls;
using SkyCD.Plugin.FileFormat.Playlist.Xspf;
using SkyCD.Plugin.FileFormat.Toml.Export;
using SkyCD.Plugin.FileFormat.Xml.Export;
using SkyCD.Plugin.FileFormat.Yaml.Export;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class SaveDataLossTests
{
#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("x.txt", false)]
    [InlineData("Library\\x.txt", true)]
    public async Task CscdCollisionWarningUsesPreservedLibraryPath(string rootFileName, bool expectCollision)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.cscd");
        var formats = new FileFormatManager([new LegacyCscdPlugin()]);
        CatalogDocument[] documents =
        [
            new() { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new() { Id = "child", Name = "x.txt", ParentId = "library", Size = 12 },
            new() { Id = "root-file", Name = rootFileName, Size = 12 }
        ];
        var warned = false;
        await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            warned = preview.Items.Any(item =>
                item.Name == "Entries merged on reopen because paths normalize to the same name");
            return Task.FromResult(false);
        }, selectedFormatId: "legacy-cscd");
        Assert.Equal(expectCollision, warned);
    }
#endif

    private const string FileId = "file-1";
    private const string ParentId = "root-1";
    private const string SizeMarker = "12345";
    private const string StatusMarker = "status-marker";
    private const string PropertyKey = "custom-property";
    private const string PropertyMarker = "property-marker";

    [Theory]
    [InlineData("skycd-json", ".json", "")]
    [InlineData("advanced-skycd", ".ascd", "")]
#if MARKETPLACE_CONFORMANCE
    [InlineData("legacy-scd", ".scd", "id|parentId|status|property:custom-property|property:Path")]
    [InlineData("legacy-cscd", ".cscd", "id|parentId|status|property:custom-property|property:Path")]
    [InlineData("skycd-csv", ".csv", "status|property:custom-property|property:Path")]
    [InlineData("skycd-yaml", ".yaml", "status|property:custom-property|property:Path")]
    [InlineData("skycd-toml", ".toml", "status|property:custom-property|property:Path")]
    [InlineData("skycd-m3u", ".m3u",
        "id|parentId|kind|size|status|property:custom-property|property:Path")]
    [InlineData("skycd-pls", ".pls", "id|parentId|kind|status|property:custom-property|property:Path")]
    [InlineData("skycd-xspf", ".xspf",
        "id|parentId|kind|size|status|property:custom-property|property:Path")]
    [InlineData("skycd-html", ".html", "status|property:custom-property|property:Path")]
    [InlineData("skycd-md", ".md", "status|property:custom-property|property:Path")]
    [InlineData("skycd-txt-list", ".txt",
        "id|parentId|status|property:custom-property|property:Path")]
    [InlineData("skycd-xml-catalog", ".xml", "")]
    [InlineData("skycd-xml-list", ".xml", "id|parentId")]
#endif
    public async Task DeclaredLoss_MatchesWhatTheWriterActuallyDrops(string formatId, string extension,
        string expectedLostText)
    {
        using var workspace = new TestWorkspace();
        var manager = new FileFormatManager(CreateProviders());
        var entries = BuildEntries();
        var scope = CatalogScope();
        var rows = BuildRows();

        var loss = await manager.AssessDataLossAsync(formatId, "catalog" + extension, entries, scope, CancellationToken.None);
        var lost = expectedLostText.Length == 0
            ? Array.Empty<string>()
            : expectedLostText.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var declared = loss
            .Where(item => item.Category == FileFormatDataLossCategories.Entries)
            .Select(item => item.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(lost.OrderBy(name => name, StringComparer.Ordinal), declared);

        Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.Collections);
        Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.Loans);

        var path = workspace.GetPath("catalog" + extension);

        var output = CatalogWritePreparation.BuildOutput(BuildDocuments(), rows, null);
        await manager.WriteCatalogFileAsync(formatId, path, new CatalogItemCollection(output.Records, output.Properties));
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
        Assert.DoesNotContain("Wishlist", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogLocations_RoundTripDefinitionsAndItemReferences(bool ascd)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(ascd ? "catalog.ascd" : "catalog.json");
        var formatId = ascd ? "advanced-skycd" : "skycd-json";
        var manager = new FileFormatManager([new JsonWriterFixture(), LegacyAscdReaderFixture.CreateReader()]);
        var service = new CatalogSaveService(manager);
        var catalogProperties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["locationDefinitions"] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = "archive",
                    ["name"] = "Archive",
                    ["isGeographic"] = false,
                    ["floor"] = "2"
                }
            }
        });
        CatalogDocument[] entries =
        [
            new()
            {
                Id = "disc", Name = "Disc", Type = CatalogDocumentType.Media,
                Properties = new PropertiesCollection
                {
                    ["skycd.item_location"] = new Dictionary<string, object?>
                    {
                        ["sourceId"] = "archive"
                    }
                }
            },
            new() { Id = "folder", Name = "Folder", ParentId = "disc", Type = CatalogDocumentType.Folder }
        ];
        var scope = CatalogScopeDataService.Collect([], []);

        if (ascd)
        {
            Assert.True(await service.SaveAsync(target, entries, scope, _ => Task.FromResult(false),
                catalogProperties: catalogProperties));
        }
        else
        {
            await service.ExportAsync(target, formatId, entries, scope, catalogProperties: catalogProperties);
        }

        object? payload;
        if (ascd)
        {
            using var readCatalog = await manager.ReadCatalog(target, formatId);
            payload = await CatalogFileImport.ReadAsync(readCatalog, System.Threading.CancellationToken.None);
        }
        else
        {
            await using var stream = File.OpenRead(target);
            payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(stream);
        }

        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        CatalogImport.ReplaceContents(repositories, payload, formatId, () => { });

        var catalogRepository = Assert.IsType<SkyCD.Documents.Repository.CatalogDocumentRepository>(
            repositories.For<CatalogDocument>());
        var saved = catalogRepository.Get("disc")!;
        var location = Assert.IsType<Dictionary<string, object?>>(saved.Properties["skycd.item_location"]);
        Assert.Equal("archive", location["sourceId"]);
        Assert.False(saved.Properties.ContainsKey("LocationId"));
        var savedCatalogProperties = ((CatalogPropertiesDocumentRepository)
            repositories.For<CatalogPropertiesDocument>()).ReadProperties();
        var definitions = Assert.IsAssignableFrom<IEnumerable<object?>>(
            CatalogItemProjection.NormalizeStorageContainers(savedCatalogProperties["locationDefinitions"], 0));
        var definition = Assert.IsType<Dictionary<string, object?>>(Assert.Single(definitions));
        Assert.Equal("archive", definition["id"]);
        Assert.Equal("Archive", definition["name"]);
        Assert.Equal("2", definition["floor"]);
    }

#if MARKETPLACE_CONFORMANCE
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

        var import = await CatalogFileImport.ReadAsync(await manager.ReadCatalog(target, formatId), System.Threading.CancellationToken.None);
        var disc = Assert.Single(CatalogImport.ExtractCatalogEntriesForFormat(import, formatId, () => { }),
            entry => entry.Name == "Demo disc");
        Assert.Equal(CatalogDocumentType.Folder, disc.Type);
    }
#endif

    [Fact]
    public void LossLines_LocalizeEveryCategoryFieldAndLabel()
    {
        var keys = new[]
        {
            AppUiKeys.SaveDataLoss, AppUiKeys.SaveDataLossIntro, UiKeys.SaveDataLossSaveAnyway,
            UiKeys.SaveDataLossDoNotSave, AppUiKeys.DataLossItemLine, AppUiKeys.DataLossItemLineWithSample,
            AppUiKeys.DataLossCategoryEntries, AppUiKeys.DataLossCategoryCollections, AppUiKeys.DataLossCategoryStatuses,
            AppUiKeys.DataLossCategoryTags,
            AppUiKeys.DataLossTagDefinitions,
            AppUiKeys.DataLossCategoryLoans, AppUiKeys.DataLossCategoryBorrowers, AppUiKeys.DataLossCategoryScanExclusions,
            AppUiKeys.DataLossFieldId, AppUiKeys.DataLossFieldParentId,
            AppUiKeys.DataLossFieldKind, AppUiKeys.DataLossFieldSize, AppUiKeys.DataLossFieldStatus,
            AppUiKeys.DataLossFieldContentsState,
            AppUiKeys.DataLossFieldProperties, AppUiKeys.DataLossFieldProperty, AppUiKeys.DataLossVirtualCollections,
            AppUiKeys.DataLossStatusDefinitions, AppUiKeys.DataLossScanRules,
            AppUiKeys.DataLossActiveLoans, AppUiKeys.DataLossContacts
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
        ]);

        Assert.Equal(9, lines.Count);
        Assert.Contains(lines, line => line.Contains(LocalizationService.Current.Get(AppUiKeys.DataLossFieldContentsState),
            StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("custom-property", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("One, Two", StringComparison.Ordinal));
        Assert.All(lines, line => Assert.DoesNotContain('_', line));
    }

    [Fact]
    public void LossLines_TranslateCanonicalSizePrecisionInLithuanian()
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lines = CatalogDataLossText.BuildLines(
                [new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.SizePrecision, 1)]);

            Assert.Contains("Dydžio tikslumas", Assert.Single(lines), StringComparison.Ordinal);
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Theory]
    [InlineData("Size precision")]
    [InlineData("Stored folder sizes")]
    [InlineData("Entry names changed by Windows-1252 encoding")]
    [InlineData("Network entry kinds cannot be reliably retained")]
    [InlineData("Entry names changed by legacy path syntax")]
    public void LossLines_LeaveLegacyEnglishLabelsUntranslated(string name)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lines = CatalogDataLossText.BuildLines(
                [new(FileFormatDataLossCategories.Entries, name, 1)]);

            var line = Assert.Single(lines);
            Assert.Contains(name, line, StringComparison.Ordinal);
            Assert.DoesNotContain("Dydžio tikslumas", line, StringComparison.Ordinal);
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Fact]
    public async Task DecliningConfirmation_DoesNotCreateOrTouchTheTarget()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager([new LossyWriterFixture()]));
        var target = workspace.GetPath("catalog.lossy");

        var confirmed = false;
        var saved = await service.SaveAsync(target, BuildDocuments(), [], preview =>
        {
            confirmed = true;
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
        var service = new CatalogSaveService(new FileFormatManager([new LossyWriterFixture()]));
        var target = workspace.GetPath("catalog.lossy");

        var saved = await service.SaveAsync(target, BuildDocuments(), CatalogScope(), confirmLoss: null);

        Assert.True(saved);
        Assert.Contains("Track.mp3", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task EmptyCatalogAndLosslessFormat_SaveWithoutConfirmation()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.ascd");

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
    public async Task AscdSaveAsDecliningCatalogScopeLossDoesNotWrite()
    {
        using var workspace = new TestWorkspace();
        var service = new CatalogSaveService(new FileFormatManager(CreateProviders()));
        var target = workspace.GetPath("catalog.ascd");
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
        var service = new CatalogSaveService(new FileFormatManager([new LossyWriterFixture()]));
        var target = workspace.GetPath("catalog.lossy");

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
    public async Task WriterDefaultAssessmentStillReportsHostScope()
    {
        var manager = new FileFormatManager([new PlainThirdPartyPlugin()]);
        var scope = CatalogScope();
        var loss = await manager.AssessDataLossAsync("third-party", "catalog.bin", BuildEntries(), scope, CancellationToken.None);
        Assert.Equal(scope, loss);
    }

    [Fact]
    public async Task WriterEntryWarningsAreCombinedWithHostScope()
    {
        var manager = new FileFormatManager([new ScopeAwarePlugin()]);
        var scope = CatalogScope();
        var loss = await manager.AssessDataLossAsync("scope-aware", "catalog.bin", BuildEntries(), scope, CancellationToken.None);
        Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.Entries);
        Assert.Equal(scope, loss.Skip(1));
    }

    private static void AssertField(string text, string marker, bool expected) =>
        Assert.Equal(expected, text.Contains(marker, StringComparison.Ordinal));

    private static async Task<string> ReadOutputAsync(string formatId, string path)
    {
        if (formatId is "legacy-cscd" or "advanced-skycd")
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

    private static ICatalog BuildEntries() =>
        new CatalogItemCollection(BuildDocuments().Select(document => CatalogItemProjection.Read(document)));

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
    [InlineData("advanced-skycd", ".ascd")]
    public async Task SplitPartCanReopenWhenItsParentWasWrittenToAnotherPart(string formatId, string extension)
    {
        var folder = new CatalogDocument { Id = "folder", Name = "Folder A", Type = CatalogDocumentType.Folder };
        var file = new CatalogDocument { Id = "file", ParentId = folder.Id, Name = "test.txt", Size = 24 };
        var all = new Dictionary<string, CatalogDocument> { [folder.Id] = folder, [file.Id] = file };
        var manager = new FileFormatManager(CreateProviders());
        var fileName = "part-2" + extension;
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath(fileName);
        var rows = CatalogSaveSnapshot.BuildStandaloneRows([file]);
        var output = CatalogWritePreparation.BuildOutput([file], rows, null);
        Assert.Null(Assert.Single(output.Records).ParentId);
        await manager.WriteCatalogFileAsync(formatId, path, new CatalogItemCollection(output.Records, output.Properties));
        var import = await CatalogFileImport.ReadAsync(await manager.ReadCatalog(path, formatId), System.Threading.CancellationToken.None);
        var reopened = CatalogImport.ExtractCatalogEntriesForFormat(import, formatId, () => { });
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

    private static SkyCD.SDK.Capabilities.IPluginCapability[] CreateProviders() =>
    [
        LegacyAscdReaderFixture.CreateReader(),
        new JsonWriterFixture(),
#if MARKETPLACE_CONFORMANCE
        new LegacyScdPlugin(),
        new LegacyCscdPlugin(),
        new CsvCatalogPlugin(),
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
#endif
    ];

    [Fact]
    public async Task CatalogMetadataLossIsReportedForWriterWithoutPropertySupport()
    {
        var formats = new FileFormatManager([new LossyWriterFixture()]);
        var catalog = new CatalogItemCollection([], new SkyCD.SDK.Properties.PropertiesCollection
        {
            ["skycd.tag_definitions"] = new[] { new { id = "favorite", name = "Favorite" } }
        });
        var loss = await formats.AssessDataLossAsync("lossy-fixture", "catalog.lossy", catalog, [], CancellationToken.None);
        Assert.Contains(loss, item => item.Category == FileFormatDataLossCategories.CatalogMetadata &&
            item.Name == "skycd.tag_definitions");
    }

    private sealed class LossyWriterFixture : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat =>
            new("lossy-fixture", "Lossy test writer", [".lossy"], [], false, true);

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>(
                [new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.Status, 1)]);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            var records = catalog.Items.GetAll(cancellationToken);
            await using var target = File.Create(destinationPath);
            await using var output = new StreamWriter(target, leaveOpen: true);
            await foreach (var record in records.WithCancellation(cancellationToken))
            {
                await output.WriteLineAsync(record.Name.AsMemory(), cancellationToken);
            }

            await output.FlushAsync(cancellationToken);
            return target.Length;
        }
    }

    private sealed class PlainThirdPartyPlugin : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat =>
            new("third-party", "Third party", [".bin"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }

    private sealed class ScopeAwarePlugin : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat =>
            new("scope-aware", "Scope aware", [".bin"], [], false, true);

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>(
                [new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.Size, 1)]);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }
}

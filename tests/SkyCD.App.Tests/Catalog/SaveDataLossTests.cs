using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using static SkyCD.App.Tests.DataLossFixture;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using SkyCD.SDK.Database.Catalog;

using SkyCD.App.Views;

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
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Writing;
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
        var formats = new FileFormatManager([LegacyCscdFixture.Create()]);
        CatalogDocument[] documents =
        [
            new() { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder },
            new() { Id = "child", Name = "x.txt", ParentId = "library", Size = 12 },
            new() { Id = "root-file", Name = rootFileName, Size = 12 }
        ];
        var warned = false;
        await new CatalogSaveService(formats).SaveAsync(target, documents, new FileFormatDataLossCollection(), preview =>
        {
            warned = preview.Items.CustomReasonCounts.Values.Any(count => count > 0);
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
        var expectedCategories = lost.Where(name => name != "parentId" || formatId is not ("legacy-scd" or "legacy-cscd")).Select(name => name switch
        {
            "id" => FileFormatDataLossCategories.EntryIds,
            "parentId" => FileFormatDataLossCategories.EntryParentIds,
            "kind" => FileFormatDataLossCategories.EntryKinds,
            "size" => FileFormatDataLossCategories.EntrySizes,
            "status" => FileFormatDataLossCategories.EntryStatuses,
            _ => FileFormatDataLossCategories.EntryProperties
        }).ToHashSet();
        if (formatId is "skycd-m3u" or "skycd-pls" or "skycd-xspf") expectedCategories.Add(FileFormatDataLossCategories.Entries);
        var declared = loss.CategoryCounts.Where(pair => pair.Value > 0 && pair.Key is not FileFormatDataLossCategories.CatalogMetadata
            and not FileFormatDataLossCategories.Statuses).Select(pair => pair.Key).Order().ToArray();
        Assert.Equal(expectedCategories.Order(), declared);
        Assert.Equal(2, loss["Virtual collections"]);
        Assert.Equal(1, loss["Active loans"]);

        var path = workspace.GetPath("catalog" + extension);

        var output = CatalogWritePreparation.BuildOutput(BuildDocuments(), rows, null);
        await manager.WriteCatalogFileAsync(formatId, path, new CatalogItemCollection(output.Records, output.Properties));
        var text = await ReadOutputAsync(formatId, path);
        Assert.Contains("Track.mp3", text);
        AssertField(text, "Root Folder", formatId is not ("skycd-m3u" or "skycd-pls" or "skycd-xspf"));
        AssertField(text, FileId, !lost.Contains("id"));
        AssertField(text, ParentId, !lost.Contains("parentId"));
        var sizeMarker = formatId is "legacy-scd" or "legacy-cscd" ? "12.0556640" : SizeMarker;
        AssertField(text, sizeMarker, !lost.Contains("size"));
        AssertField(text, StatusMarker, !lost.Contains("status"));
        AssertField(text, PropertyKey, !lost.Contains("property:" + PropertyKey));
        AssertField(text, PropertyMarker,
            !lost.Contains("property:" + PropertyKey));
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
        var scope = CatalogScopeDataService.Collect([]);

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

        var catalogRepository = Assert.IsType<CatalogDocumentRepository>(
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
        var manager = new FileFormatManager([new LegacyScdPlugin(), LegacyCscdFixture.Create()]);
        var service = new CatalogSaveService(manager);
        var target = workspace.GetPath("catalog" + extension);
        CatalogDocument[] documents =
        [
            new() { Id = "disc", Name = "Demo disc", Type = CatalogDocumentType.Media },
            new() { Id = "folder", Name = "Regular folder", Type = CatalogDocumentType.Folder },
            new() { Id = "file", ParentId = "folder", Name = "Track.mp3", Type = CatalogDocumentType.File, Size = 24 }
        ];
        CatalogSavePreview? warning = null;

        var saved = await service.SaveAsync(target, documents, new FileFormatDataLossCollection(), preview =>
        {
            warning = preview;
            return Task.FromResult(true);
        });

        Assert.True(saved);
        Assert.NotNull(warning);
        Assert.Equal(1, warning.Items[FileFormatDataLossCategories.EntryKinds]);

        var import = await CatalogFileImport.ReadAsync(await manager.ReadCatalog(target, formatId), System.Threading.CancellationToken.None);
        var disc = Assert.Single(CatalogImport.ExtractCatalogEntriesForFormat(import, formatId, () => { }),
            entry => entry.Name == "Demo disc");
        Assert.Equal(CatalogDocumentType.Folder, disc.Type);
    }
#endif

    [Fact]
    public void LossLines_LocalizeEveryCategoryFieldAndLabel()
    {
        var loss = new FileFormatDataLossCollection();
        foreach (var category in Enum.GetValues<FileFormatDataLossCategories>()) loss.Add(category, 2);
        loss.Add("plugin.example.custom_warning", 3);
        loss.Add("plugin.example.custom_warning", 4);
        var lines = MainWindow.BuildSaveDataLossQuestion(new CatalogSavePreview("Test format", loss)).Details;
        Assert.Equal(Enum.GetValues<FileFormatDataLossCategories>().Length + 1, lines.Count);
        Assert.Contains(lines, line => line.Contains("plugin.example.custom_warning", StringComparison.Ordinal) && line.Contains("7", StringComparison.Ordinal));
    }

    [Fact]
    public void LossLines_ResolveQualifiedPluginReasonsAndAggregateCounts()
    {
        var localizer = LocalizationService.Current;
        const string domain = "plugins.test.data_loss";
        localizer.Register(domain, _ => "warning: Format-specific limitation");
        try
        {
            var loss = Loss(domain + ".warning", 2);
            loss.Add(domain + ".warning", 3);
            var lines = MainWindow.BuildSaveDataLossQuestion(new CatalogSavePreview("Test format", loss)).Details;
            var line = Assert.Single(lines);
            Assert.Contains("Format-specific limitation", line, StringComparison.Ordinal);
            Assert.Contains("5", line, StringComparison.Ordinal);
        }
        finally
        {
            localizer.Unregister(domain);
        }
    }

    [Fact]
    public void LossLines_TranslateCanonicalSizePrecisionInLithuanian()
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lines = MainWindow.BuildSaveDataLossQuestion(
                new CatalogSavePreview("Test format", Loss(FileFormatDataLossCategories.EntrySizes, 1))).Details;

            Assert.Contains("Įrašų dydžiai", Assert.Single(lines), StringComparison.Ordinal);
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
            var lines = MainWindow.BuildSaveDataLossQuestion(
                new CatalogSavePreview("Test format", Loss(name, 1))).Details;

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
        var saved = await service.SaveAsync(target, BuildDocuments(), new FileFormatDataLossCollection(), preview =>
        {
            confirmed = true;
            Assert.True(preview.Items.HasLoss);
            return Task.FromResult(false);
        });
        Assert.True(confirmed);
        Assert.False(saved);
        Assert.False(File.Exists(target));

        await File.WriteAllTextAsync(target, "original");
        saved = await service.SaveAsync(target, BuildDocuments(), new FileFormatDataLossCollection(), _ => Task.FromResult(false));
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
        var saved = await service.SaveAsync(target, [], new FileFormatDataLossCollection(), _ =>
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
            Assert.Equal(scope.CustomReasonCounts, preview.Items.CustomReasonCounts.Where(pair => pair.Value > 0).ToDictionary());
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
        Assert.Equal(1, preview.Items["Active loans"]);
        Assert.Contains(preview.Items.CategoryCounts, pair => pair.Value > 0);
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
        Assert.Equal(scope.CustomReasonCounts, loss.CustomReasonCounts.Where(pair => pair.Value > 0).ToDictionary());
    }

    [Fact]
    public async Task WriterEntryWarningsAreCombinedWithHostScope()
    {
        var manager = new FileFormatManager([new ScopeAwarePlugin()]);
        var scope = CatalogScope();
        var loss = await manager.AssessDataLossAsync("scope-aware", "catalog.bin", BuildEntries(), scope, CancellationToken.None);
        Assert.Contains(loss.CategoryCounts, pair => pair.Value > 0);
        Assert.Equal(scope.CustomReasonCounts, loss.CustomReasonCounts);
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

    private static FileFormatDataLossCollection CatalogScope()
    {
        var loss = Loss("Virtual collections", 2);
        loss.Add("Active loans", 1);
        return loss;
    }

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

    private static SkyCD.SDK.Plugins.IPluginCapability[] CreateProviders() =>
    [
        LegacyAscdReaderFixture.CreateReader(),
        new JsonWriterFixture(),
#if MARKETPLACE_CONFORMANCE
        new LegacyScdPlugin(),
        LegacyCscdFixture.Create(),
        new CsvCatalogPlugin(),
        new YamlCatalogPlugin(),
        new TomlCatalogPlugin(),
        new M3uCatalogPlugin(),
        new PlsCatalogPlugin(),
        new XspfCatalogPlugin(),
        new HtmlCatalogExportPlugin(),
        new MarkdownCatalogExportPlugin(new TestTranslationRegistry()),
        new PlainTextListExportPlugin(new TestTranslationRegistry()),
        new XmlCatalogExportPlugin(new TestTranslationRegistry()),
        new XmlListExportPlugin()
#endif
    ];

    [Fact]
    public async Task CatalogMetadataLossIsReportedForWriterWithoutPropertySupport()
    {
        var formats = new FileFormatManager([new LossyWriterFixture()]);
        var catalog = new CatalogItemCollection([], new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
        {
            ["skycd.tag_definitions"] = new[] { new { id = "favorite", name = "Favorite" } }
        });
        var loss = await formats.AssessDataLossAsync("lossy-fixture", "catalog.lossy", catalog, new FileFormatDataLossCollection(), CancellationToken.None);
        Assert.Equal(1, loss[FileFormatDataLossCategories.CatalogMetadata]);
    }

    private sealed class LossyWriterFixture : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("lossy-fixture", "Lossy test writer", [".lossy"], [], false, true);

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult(Loss(FileFormatDataLossCategories.EntryStatuses, 1));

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

    private sealed class PlainThirdPartyPlugin : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("third-party", "Third party", [".bin"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }

    private sealed class ScopeAwarePlugin : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("scope-aware", "Scope aware", [".bin"], [], false, true);

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult(Loss(FileFormatDataLossCategories.EntrySizes, 1));

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }
}

using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using static SkyCD.App.Tests.DataLossFixture;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using Xunit;
using SkyCD.TestSupport;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed class ExportFormatTests
{
    [Fact]
    public void DefaultsPreferMatchingFormatsAndFallBackToHighestPriority()
    {
        var manager = new FileFormatManager([
            new FixtureFormat("a-export", ".csv", priority: 1),
            new FixtureFormat("b-export", ".html", priority: 3),
            new FixtureCatalog("catalog", ".scd", priority: 5)
        ]);

        Assert.Equal("catalog", manager.GetDefaultWritingFormatId("unknown.file"));
        Assert.Equal("b-export", manager.GetDefaultExportFormatId("catalog.scd"));
        Assert.Equal("catalog", manager.GetDefaultWritingFormatId("catalog.csv"));
        Assert.Equal("a-export", manager.GetDefaultExportFormatId("catalog.csv"));
        Assert.Equal("catalog", manager.GetWritableFormats()[0].FormatId);
        Assert.Equal("b-export", manager.GetExportFormats()[0].FormatId);
    }

    [Fact]
    public async Task ReaderLoadsTheSelectedFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.scd");
        await File.WriteAllTextAsync(path, "catalog contents");
        IFileFormatService service = new FileFormatManager([new FixtureCatalog("catalog", ".scd")]);

        IFileReaderCapability reader = service.GetReader(path);
        using var catalog = new CatalogItemCollection([]);
        await reader.ReadAsync(path, catalog);
        var result = await catalog.Items.GetAll().SingleAsync();

        Assert.Equal("catalog", reader.SupportedFormat.FormatId);
        Assert.Equal("catalog contents", result.Name);
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void MarkedWriterAppearsInExportAndStaysOutOfSaveAs()
    {
        var manager = new FileFormatManager([new MarkedExporter()]);

        Assert.Empty(manager.GetCatalogSaveFormats());
        Assert.Null(manager.GetDefaultWritingFormatId("report.data"));
        Assert.Equal("marked", Assert.Single(manager.GetExportFormats()).FormatId);
        Assert.Equal("marked", manager.GetDefaultExportFormatId("report.data"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fixture-csv")]
    public async Task WriterThatCannotRead_IsExportOnly(string? selectedFormatId)
    {
        var catalog = new FixtureFormat("fixture-csv", ".csv");
        var manager = new FileFormatManager([catalog]);
        var service = new CatalogSaveService(manager);
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.csv");

        Assert.DoesNotContain(manager.GetOpenFormats(), format => format.FormatId == "fixture-csv");
        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() =>
            service.SaveAsync(path, BuildDocuments(), new FileFormatDataLossCollection(), confirmLoss: null, selectedFormatId: selectedFormatId));
        Assert.False(File.Exists(path));

        await service.ExportAsync(path, "fixture-csv", BuildDocuments(), new FileFormatDataLossCollection());
        Assert.Equal("fixture-csv", await File.ReadAllTextAsync(path));
        await Assert.ThrowsAsync<FileFormatNotReadableException>(() => manager.ReadCatalog(path, "fixture-csv"));
    }

    [Fact]
    public void GetExportFilters_ExcludesCatalogSaveFormats()
    {
        var manager = new FileFormatManager(
            [new FixtureFormat("fixture-json", ".json"), new FixtureCatalog("fixture-catalog", ".scd"),
                new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-md", ".md")]);

        var filters = manager.GetExportFilters(out var exports);

        Assert.Equal(["fixture-html", "fixture-json", "fixture-md"], exports.Select(format => format.FormatId));
        Assert.Equal(["*.html", "*.json", "*.md"], filters.Select(filter => filter.Patterns![0]));
        Assert.Contains(manager.GetSaveFormats(), format => format.FormatId == "fixture-catalog");
    }

    [Theory]
    [InlineData(null, "fixture-html", "html")]
    [InlineData("", "fixture-html", "html")]
    [InlineData("fixture-MD", "fixture-md", "md")]
    [InlineData("uninstalled-plugin", "fixture-html", "html")]
    public void ExportPickerOptions_PreselectTheRememberedFormatAndFallBackToTheDefault(
        string? lastExportFormatId, string expectedFormatId, string expectedExtension)
    {
        var manager = new FileFormatManager(
            [new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-json", ".json"),
                new FixtureFormat("fixture-md", ".md")]);
        var filters = manager.GetExportFilters(out var formats);

        var options = MainWindow.BuildExportPickerOptions(filters, formats, "Export catalog", lastExportFormatId);

        var expectedIndex = formats.ToList().FindIndex(format => format.FormatId == expectedFormatId);
        Assert.Same(filters[expectedIndex], options.SuggestedFileType);
        Assert.Equal(expectedExtension, options.DefaultExtension);
        Assert.Same(filters, options.FileTypeChoices);
    }

    [Fact]
    public async Task SuccessfulExport_ReturnsTheFormatActuallyWritten()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-md", ".md")]));
        using var workspace = new TestWorkspace();

        var exported = await service.ExportWithElevatedRetryAsync(
            workspace.GetPath("report.md"), null, BuildDocuments(), new FileFormatDataLossCollection(), null);

        Assert.Equal("fixture-md", exported);
    }

    [Fact]
    public async Task FailedExport_ThrowsInsteadOfReturningAFormatId()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-md", ".md")]));
        using var workspace = new TestWorkspace();

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() =>
            service.ExportWithElevatedRetryAsync(workspace.GetPath("report.unknown"), null, BuildDocuments(), new FileFormatDataLossCollection(), null));
    }

    [Fact]
    public void AppOptionsDocument_PersistsLastExportFormatIdAcrossRepositoryInstances()
    {
        using var sandbox = new AppDataSandbox();
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        var repositories = provider.Resolve<RepositoryManager>();
        var optionsRepository = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();

        Assert.Null(optionsRepository.GetOrCreateAppOptions().LastExportFormatId);
        var options = optionsRepository.GetOrCreateAppOptions();
        options.LastExportFormatId = "skycd-html";
        optionsRepository.Save(AppOptionsDocument.DocumentId, options);

        Assert.Equal("skycd-html", optionsRepository.GetOrCreateAppOptions().LastExportFormatId);
    }

    [WindowsTheory("Requires Windows ACL semantics for denied-export elevation.")]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeniedExport_RetriesOnlyWithAnElevatedCommitAndPreservesSelectedFormat(bool? commitSucceeds)
    {

        var service = new CatalogSaveService(new FileFormatManager(
            [new FixtureFormat("fixture-xml-catalog", ".xml"), new FixtureFormat("fixture-xml-list", ".xml")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");
        await File.WriteAllTextAsync(target, "original");
        File.SetAttributes(target, FileAttributes.ReadOnly);
        string? stagedPath = null;

        async Task<bool> CommitAsync(string staged, string destination)
        {
            stagedPath = staged;
            Assert.Equal(target, destination);
            Assert.Equal("original", await File.ReadAllTextAsync(destination));
            Assert.Equal("fixture-xml-list", await File.ReadAllTextAsync(staged));
            if (commitSucceeds != true) return false;

            File.SetAttributes(destination, FileAttributes.Normal);
            return ElevatedCatalogSave.Commit(staged, destination) == 0;
        }

        try
        {
            var export = service.ExportWithElevatedRetryAsync(target, "fixture-xml-list", BuildDocuments(), new FileFormatDataLossCollection(),
                commitSucceeds.HasValue ? CommitAsync : null);
            if (commitSucceeds == true)
            {
                await export;
                Assert.Equal("fixture-xml-list", await File.ReadAllTextAsync(target));
            }
            else
            {
                await Assert.ThrowsAsync<CatalogSaveIOException>(() => export);
                Assert.Equal("original", await File.ReadAllTextAsync(target));
            }

            Assert.Equal(commitSucceeds.HasValue, stagedPath is not null);
            Assert.False(File.Exists(stagedPath));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(target, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task CancelledExport_PreservesDestinationAndDoesNotRequestElevation()
    {
        var service = new CatalogSaveService(new FileFormatManager([new FixtureFormat("fixture-xml-list", ".xml")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.xml");
        await File.WriteAllTextAsync(target, "original");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExportWithElevatedRetryAsync(
            target, "fixture-xml-list", BuildDocuments(), new FileFormatDataLossCollection(),
            (_, _) => throw new InvalidOperationException("Elevation must not be requested for a cancelled export."),
            new CancellationToken(canceled: true)));

        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
    }

    [Theory]
    [InlineData("export.scd", "fixture-html")]
    [InlineData("export.scd", null)]
    [InlineData("export.xml", null)]
    public async Task InvalidOrAmbiguousExportTargetIsLeftUntouched(string fileName, string? selectedFormatId)
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new FixtureCatalog("fixture-catalog", ".scd"), new FixtureFormat("fixture-html", ".html"),
                new FixtureFormat("fixture-xml-catalog", ".xml"), new FixtureFormat("fixture-xml-list", ".xml")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(fileName);
        await File.WriteAllTextAsync(target, "original");

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(async () =>
            await service.ExportAsync(target, selectedFormatId, BuildDocuments(), new FileFormatDataLossCollection()));

        Assert.Equal("original", await File.ReadAllTextAsync(target));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "fixture-html")]
    public async Task LossyExportWritesTheTarget(bool targetExists, string? selectedFormatId)
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new FixtureFormat("fixture-json", ".json"), new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-md", ".md")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.html");
        if (targetExists)
        {
            await File.WriteAllTextAsync(target, "previous export");
        }

        var scope = Loss(FileFormatDataLossCategories.Statuses, 13);
        await service.ExportAsync(target, selectedFormatId, BuildDocuments(), scope);

        Assert.Equal("fixture-html", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ExportPassesScannedModificationTimeToTheWriter()
    {
        const string timestamp = "2024-07-14T09:30:45Z";
        var writer = new FixtureFormat("fixture-format", ".fixture");
        var service = new CatalogSaveService(new FileFormatManager([writer]));
        using var workspace = new TestWorkspace();
        var documents = BuildDocuments();
        documents[1].Properties["LastWriteTime"] = timestamp;

        await service.ExportAsync(workspace.GetPath("catalog.fixture"), "fixture-format", documents, new FileFormatDataLossCollection());

        Assert.Equal(timestamp, writer.Records[1].Properties["LastWriteTime"]);
    }

    [Fact]
    public async Task ExportSurfacesWriterReportedLossAndDecliningLeavesTheTargetUntouched()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new LossyFormat("fixture-lossy", ".lossy",
                Loss(FileFormatDataLossCategories.EntryStatuses, 2))]));
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("export.lossy", "original");
        CatalogSavePreview? preview = null;

        var exported = await service.ExportWithElevatedRetryAsync(target, "fixture-lossy", BuildDocuments(), new FileFormatDataLossCollection(), null,
            confirmLoss: value =>
            {
                preview = value;
                return Task.FromResult(false);
            });

        Assert.Null(exported);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.NotNull(preview);
        Assert.Equal("fixture-lossy", preview.FormatDisplayName);
        Assert.Equal(2, preview.Items[FileFormatDataLossCategories.EntryStatuses]);
    }

    [Fact]
    public async Task ExportWritesTheTargetAfterReportedLossIsConfirmed()
    {
        var service = new CatalogSaveService(new FileFormatManager(
            [new LossyFormat("fixture-lossy", ".lossy",
                Loss(FileFormatDataLossCategories.EntryStatuses, 2))]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.lossy");
        var confirmed = false;

        var exported = await service.ExportWithElevatedRetryAsync(target, "fixture-lossy", BuildDocuments(), new FileFormatDataLossCollection(), null,
            confirmLoss: _ =>
            {
                confirmed = true;
                return Task.FromResult(true);
            });

        Assert.Equal("fixture-lossy", exported);
        Assert.True(confirmed);
        Assert.Equal("fixture-lossy", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ExportDoesNotConfirmWhenNothingWouldBeLost()
    {
        var service = new CatalogSaveService(new FileFormatManager([new FixtureFormat("fixture-lossless", ".lossless")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.lossless");
        var prompted = false;

        var exported = await service.ExportWithElevatedRetryAsync(target, "fixture-lossless", BuildDocuments(), new FileFormatDataLossCollection(), null,
            confirmLoss: _ =>
            {
                prompted = true;
                return Task.FromResult(true);
            });

        Assert.Equal("fixture-lossless", exported);
        Assert.False(prompted);
        Assert.Equal("fixture-lossless", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ExportConfirmationIncludesCatalogScopeLoss()
    {
        var service = new CatalogSaveService(new FileFormatManager([new FixtureFormat("fixture-lossless", ".lossless")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("export.lossless");
        var scope = Loss(FileFormatDataLossCategories.Statuses, 3);
        CatalogSavePreview? preview = null;

        var exported = await service.ExportWithElevatedRetryAsync(target, "fixture-lossless", BuildDocuments(), scope, null,
            confirmLoss: value =>
            {
                preview = value;
                return Task.FromResult(false);
            });

        Assert.Null(exported);
        Assert.False(File.Exists(target));
        Assert.Equal(3, preview!.Items[FileFormatDataLossCategories.Statuses]);
    }

    private sealed class MarkedExporter() : FixtureCatalog("marked", ".data"), IFileExporterCapability;

    private sealed class FixtureFormat(string id, string extension, int priority = 0)
        : FixtureWriter(id, extension, canRead: false, priority), IFileExporterCapability;

    private sealed class LossyFormat(string id, string extension, FileFormatDataLossCollection entryLoss)
        : FixtureWriter(id, extension, canRead: false, priority: 0), IFileExporterCapability
    {
        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            Task.FromResult<FileFormatDataLossCollection>(entryLoss);
    }

    private class FixtureCatalog(string id, string extension, int priority = 0)
        : FixtureWriter(id, extension, canRead: true, priority), IFileReaderCapability
    {
        public async Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken)
        {
            var name = await File.ReadAllTextAsync(sourcePath, cancellationToken);
            var record = new CatalogItem("fixture", name, CatalogItemKind.File);
            await catalog.Items.ReplaceAsync(ReadRecordsAsync(record), cancellationToken).ConfigureAwait(false);
        }

        private static async IAsyncEnumerable<CatalogItem> ReadRecordsAsync(CatalogItem record)
        {
            await Task.Yield();
            yield return record;
        }
    }

    private abstract class FixtureWriter(string id, string extension, bool canRead, int priority) : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => new(id, id, [extension], [], canRead, true) { Priority = priority };
        public IReadOnlyList<CatalogItem> Records { get; private set; } = [];

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            var records = catalog.Items.GetAll(cancellationToken);
            Records = await records.ToArrayAsync(cancellationToken);
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            await target.WriteAsync(System.Text.Encoding.UTF8.GetBytes(id), cancellationToken);
            return target.Length;
        }
    }

    private static List<CatalogDocument> BuildDocuments() =>
    [
        new()
        {
            Id = "root-1",
            Name = "Root Folder",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music" }
        },
        new()
        {
            Id = "file-1",
            ParentId = "root-1",
            Name = "Track.mp3",
            Type = CatalogDocumentType.File,
            Size = 12345,
            Properties = new PropertiesCollection { ["Path"] = @"C:\Music\Track.mp3" }
        }
    ];
}

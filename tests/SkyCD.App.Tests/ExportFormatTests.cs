using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

public sealed class ExportFormatTests
{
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
            service.SaveAsync(path, BuildDocuments(), [], confirmLoss: null, selectedFormatId: selectedFormatId));
        Assert.False(File.Exists(path));

        await service.ExportAsync(path, "fixture-csv", BuildDocuments(), []);
        Assert.Equal("fixture-csv", await File.ReadAllTextAsync(path));
        await using var source = File.OpenRead(path);
        await Assert.ThrowsAsync<FileFormatNotReadableException>(() => manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "fixture-csv",
            Source = source
        }));
    }

    [Fact]
    public void GetExportFilters_ExcludesCatalogSaveFormats()
    {
        var manager = new FileFormatManager(
            [new FixtureFormat("fixture-json", ".json"), new FixtureFormat("fixture-catalog", ".scd", canRead: true),
                new FixtureFormat("fixture-html", ".html"), new FixtureFormat("fixture-md", ".md")]);

        var filters = manager.GetExportFilters(out var exports);

        Assert.Equal(["fixture-html", "fixture-json", "fixture-md"], exports.Select(format => format.FormatId));
        Assert.Equal(["*.html", "*.json", "*.md"], filters.Select(filter => filter.Patterns![0]));
        Assert.Contains(manager.GetSaveFormats(), format => format.FormatId == "fixture-catalog");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeniedExport_RetriesOnlyWithAnElevatedCommitAndPreservesSelectedFormat(bool? commitSucceeds)
    {
        if (!OperatingSystem.IsWindows()) return;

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
            var export = service.ExportWithElevatedRetryAsync(target, "fixture-xml-list", BuildDocuments(), [],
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
            target, "fixture-xml-list", BuildDocuments(), [],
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
            [new FixtureFormat("fixture-catalog", ".scd", canRead: true), new FixtureFormat("fixture-html", ".html"),
                new FixtureFormat("fixture-xml-catalog", ".xml"), new FixtureFormat("fixture-xml-list", ".xml")]));
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath(fileName);
        await File.WriteAllTextAsync(target, "original");

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(async () =>
            await service.ExportAsync(target, selectedFormatId, BuildDocuments(), []));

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

        FileFormatDataLossItem[] scope = [new(FileFormatDataLossCategories.Statuses, "statusDefinitions", 13)];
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

        await service.ExportAsync(workspace.GetPath("catalog.fixture"), "fixture-format", documents, []);

        var rows = Assert.IsType<List<Dictionary<string, object?>>>(writer.Payload);
        Assert.Equal(timestamp, rows[1]["modified"]);
    }

    private sealed class FixtureFormat(string id, string extension, bool canRead = false) : IFileFormatPluginCapability
    {
        public FileFormatDescriptor SupportedFormat => new(id, id, [extension], [], canRead, true);
        public object? Payload { get; private set; }

        public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
            CancellationToken cancellationToken = default)
        {
            Payload = request.Payload;
            await request.Target.WriteAsync(System.Text.Encoding.UTF8.GetBytes(id), cancellationToken);
            return new FileFormatWriteResult { Success = true };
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

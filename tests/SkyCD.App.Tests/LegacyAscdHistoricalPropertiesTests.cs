using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Globalization;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyAscdHistoricalPropertiesTests
{
    [Fact]
    public async Task HistoricalObjectsAndXmlSurviveDesktopImportAndProviderRewrite()
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("historical.ascd");
        await WriteCatalogAsync(input,
            """{"id":"typed","name":"Earlier JSON","fullPath":"ignored/typed","status":"wrapper","properties":{"StatusName":"stored","Year":9007199254740993.0,"Details":{"I":1,"i":2,"tags":[true,null]},"Note":"{\"looks\":true}","Null":null}}""",
            """{"id":"xml","name":"Legacy XML","properties":"<properties><property name=\"Year\" value=\"2026\" /></properties>"}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var rewritten = workspace.GetPath("rewritten.ascd");
        var original = await new CatalogLoadService(formats).LoadAsync(input,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        AssertProperties(original);
        await using var stream = File.OpenRead(input);
        var payload = await formats.ReadAsync(new SkyCD.SDK.Capabilities.FileFormats.FileFormatReadRequest
        {
            FormatId = "legacy-ascd",
            FileName = Path.GetFileName(input),
            Source = stream
        });
        Assert.True(payload.Success, payload.Error);
        await formats.WriteFileAsync("legacy-ascd", rewritten, payload.Payload!);
        var reopened = await new CatalogLoadService(formats).LoadAsync(rewritten,
            (rows, _) => CatalogImportTests.Extract(rows!), new Progress<int>());
        AssertProperties(reopened);
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("fresh-profile"));
        var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
        foreach (var document in reopened)
        {
            repository.Save(document.Id, document);
        }
        AssertProperties(repository.GetAll());
    }

    [Theory]
    [InlineData("""{"same":1,"same":2}""")]
    [InlineData("""{"nested":{"same":1,"same":2}}""")]
    [InlineData("""{"items":[{"same":1,"same":2}]}""")]
    public async Task DuplicateHistoricalKeysFailBeforeTheDesktopImportCallback(string properties)
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("duplicate.ascd");
        await WriteCatalogAsync(input,
            """{"id":"good","name":"Good row","properties":{"valid":true}}""",
            $$$"""{"id":"bad","name":"Duplicate row","properties":{{{properties}}}}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var importStarted = false;
        var error = await Assert.ThrowsAsync<FileFormatReadFailedException>(() =>
            new CatalogLoadService(formats).LoadAsync(input, (payload, _) =>
            {
                importStarted = true;
                return CatalogImportTests.Extract(payload!);
            }, new Progress<int>()));
        Assert.Contains("Line 3:", error.Message);
        Assert.Contains("duplicate key 'same'", error.Message);
        Assert.False(importStarted);
    }

    [Theory]
    [InlineData("""{"":1}""")]
    [InlineData("""{"bad\u0001":1}""")]
    [InlineData("""{"number":1.00000000000000000000000000001}""")]
    public async Task UnrepresentableHistoricalPropertiesFailWithTheRecordLine(string properties)
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("unsupported.ascd");
        await WriteCatalogAsync(input,
            $$$"""{"id":"bad","name":"Unsupported row","properties":{{{properties}}}}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var error = await Assert.ThrowsAsync<FileFormatReadFailedException>(() =>
            new CatalogLoadService(formats).LoadAsync(input,
                (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>()));
        Assert.Contains("Line 2:", error.Message);
        Assert.Contains("cannot be represented without data loss", error.Message);
    }

    [Fact]
    public async Task HistoricalAliasesThatWouldCollapseOnSaveFailDesktopImport()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            using var workspace = new TestWorkspace();
            var input = workspace.GetPath("alias.ascd");
            await WriteCatalogAsync(input, """{"id":"bad","name":"Aliases","properties":{"I":1,"i":2}}""");
            var formats = new FileFormatManager([new LegacyAscdPlugin()]);
            var replacementStarted = false;
            var error = await Record.ExceptionAsync(() => new CatalogLoadService(formats).LoadAsync(input,
                (payload, _) =>
                {
                    var entries = CatalogImportTests.Extract(payload!);
                    replacementStarted = true;
                    return entries;
                }, new Progress<int>()));
            Assert.Contains("cannot be represented without data loss", Assert.IsAssignableFrom<Exception>(error)
                .GetBaseException().Message);
            Assert.False(replacementStarted);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task LegacyPathOnlyRowsStillImportWithoutHistoricalObjects()
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("paths.ascd");
        await WriteCatalogAsync(input, """{"fullPath":"Folder/report.txt","size":24}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var entries = await new CatalogLoadService(formats).LoadAsync(input,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        Assert.Contains(entries, entry => entry.Name == "report.txt" && entry.Size == 24);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalObjectsAttachToMixedFilesystemAndHttpsTerminals(bool rewrite)
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("mixed.ascd");
        await WriteCatalogAsync(input,
            """{"id":"library","name":"Named library","kind":"Folder"}""",
            """{"id":"ordinary","fullPath":" Branch /ordinary.txt","size":12}""",
            """{"id":"branch","fullPath":"Branch","kind":"Folder","size":48,"properties":{"BranchNotes":{"I":"upper","i":"lower"}}}""",
            """{"id":"file","fullPath":"Branch/report.txt","size":24,"icon":"wrapper","status":"wrapper","properties":{"Icon":"custom","StatusName":"stored","Null":null}}""",
            """{"id":"remote","fullPath":"https://example.test/branch?mode=x","size":96,"properties":{"Title":"HTTPS terminal"}}""",
            """{"id":"named","name":"Structured","parentId":"branch","properties":{"enabled":true}}""",
            """{"id":"archive","fullPath":"Archive.zip","kind":"File","size":50,"properties":{"Caption":"Archive"}}""",
            """{"id":"path-child","fullPath":"Archive.zip/asset.txt","size":12}""",
            """{"id":"named-child","name":"Named in archive","parentId":"archive"}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        if (rewrite)
        {
            await using var stream = File.OpenRead(input);
            var original = await formats.ReadAsync(new SkyCD.SDK.Capabilities.FileFormats.FileFormatReadRequest
            {
                FormatId = "legacy-ascd",
                FileName = Path.GetFileName(input),
                Source = stream
            });
            Assert.True(original.Success, original.Error);
            input = workspace.GetPath("rewritten-mixed.ascd");
            await formats.WriteFileAsync("legacy-ascd", input, original.Payload!);
        }

        var entries = await new CatalogLoadService(formats).LoadAsync(input,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("mixed-profile"));
        var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
        foreach (var document in entries)
        {
            repository.Save(document.Id, document);
        }
        var reopened = repository.GetAll();

        Assert.Equal("Named library", Assert.Single(reopened, entry => entry.Id == "library").Name);
        var branch = Assert.Single(reopened, entry => entry.Id == "branch");
        Assert.Equal(SkyCD.Documents.Enum.CatalogDocumentType.Folder, branch.Type);
        Assert.Equal("library", branch.ParentId);
        Assert.Equal(48L, branch.Size);
        var notes = Assert.IsType<Dictionary<string, object?>>(branch.Properties["BranchNotes"]);
        Assert.Equal("upper", notes["I"]);
        Assert.Equal("lower", notes["i"]);
        Assert.Equal(branch.Id, Assert.Single(reopened, entry => entry.Id == "ordinary").ParentId);
        var file = Assert.Single(reopened, entry => entry.Id == "file");
        Assert.Equal(branch.Id, file.ParentId);
        Assert.Equal(24L, file.Size);
        Assert.Equal("custom", file.Properties["Icon"]);
        Assert.Equal("stored", file.Properties["StatusName"]);
        Assert.True(file.Properties.ContainsKey("Null"));
        Assert.Null(file.Properties["Null"]);
        var remote = Assert.Single(reopened, entry => entry.Id == "remote");
        Assert.Equal(SkyCD.Documents.Enum.CatalogDocumentType.NetworkResource, remote.Type);
        Assert.Equal(96L, remote.Size);
        Assert.Equal("HTTPS terminal", remote.Properties["Title"]);
        var named = Assert.Single(reopened, entry => entry.Id == "named");
        Assert.Equal(branch.Id, named.ParentId);
        Assert.Equal(true, named.Properties["enabled"]);
        var archive = Assert.Single(reopened, entry => entry.Id == "archive");
        Assert.Equal(2L, archive.ChildrenCount);
        Assert.Equal("Archive", archive.Properties["Caption"]);
        Assert.Equal(archive.Id, Assert.Single(reopened, entry => entry.Id == "path-child").ParentId);
        Assert.Equal(archive.Id, Assert.Single(reopened, entry => entry.Id == "named-child").ParentId);
    }

    [Fact]
    public async Task AllFullPathRowsRetainLegacyNamesKindsAndIdsWhileAddingProperties()
    {
        using var workspace = new TestWorkspace();
        var legacy = workspace.GetPath("legacy.ascd");
        var historical = workspace.GetPath("typed.ascd");
        const string folder = """{"id":"unused-folder","name":"ignored folder","kind":"Folder","fullPath":"Branch","size":48}""";
        const string file = """{"id":"unused-file","name":"ignored file","fullPath":"Branch/report.txt","size":24}""";
        await WriteCatalogAsync(legacy, folder, file);
        await WriteCatalogAsync(historical, folder,
            """{"id":"unused-file","name":"ignored file","fullPath":"Branch/report.txt","size":24,"properties":{"Value":true}}""");

        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var loader = new CatalogLoadService(formats);
        var originalShape = await loader.LoadAsync(legacy,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        var opened = await loader.LoadAsync(historical,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        Assert.Equal(originalShape.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)),
            opened.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)));
        Assert.Equal(true, Assert.Single(opened, entry => entry.Name == "report.txt").Properties["Value"]);
    }

    [Theory]
    [InlineData(" Branch /report.txt", "Branch/report.txt")]
    [InlineData("https://EXAMPLE.test:443/report", "https://example.test/report")]
    public async Task MixedHistoricalPathAliasesFailBeforeReplacement(string first, string second)
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("path-alias.ascd");
        await WriteCatalogAsync(input,
            System.Text.Json.JsonSerializer.Serialize(new { fullPath = first, properties = new { property = true } }),
            System.Text.Json.JsonSerializer.Serialize(new { fullPath = second, size = 24 }),
            """{"id":"named","name":"Placed separately"}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var replacementStarted = false;
        var error = await Record.ExceptionAsync(() => new CatalogLoadService(formats).LoadAsync(input, (payload, _) =>
        {
            var entries = CatalogImportTests.Extract(payload!);
            replacementStarted = true;
            return entries;
        }, new Progress<int>()));
        Assert.Contains("resolve to the same entry", Assert.IsAssignableFrom<Exception>(error).GetBaseException().Message);
        Assert.False(replacementStarted);
    }

    [Fact]
    public async Task StructuredAndPathRecordsCannotOverwriteTheSameExplicitId()
    {
        using var workspace = new TestWorkspace();
        var input = workspace.GetPath("duplicate-id.ascd");
        await WriteCatalogAsync(input,
            """{"id":"used","name":"Structured","properties":{"value":true}}""",
            """{"id":"used","fullPath":"Branch/report.txt","size":24}""");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var error = await Record.ExceptionAsync(() => new CatalogLoadService(formats).LoadAsync(input,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>()));
        Assert.IsType<DuplicateCatalogEntryIdException>(Assert.IsAssignableFrom<Exception>(error).GetBaseException());
    }

    [Fact]
    public async Task OrdinaryAscdWriterDoesNotOverwriteCustomStatusName()
    {
        using var workspace = new TestWorkspace();
        var output = workspace.GetPath("ordinary.ascd");
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var rows = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["id"] = "ordinary", ["name"] = "Ordinary row", ["type"] = "File", ["status"] = "wrapper",
                ["properties"] = """<properties><property name="StatusName" value="custom" /></properties>"""
            }
        };
        await formats.WriteFileAsync("legacy-ascd", output, rows);
        var documents = await new CatalogLoadService(formats).LoadAsync(output,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        Assert.Equal("custom", Assert.Single(documents).Properties["StatusName"]);
    }

    private static void AssertProperties(IReadOnlyList<CatalogDocument> entries)
    {
        Assert.Equal(2, entries.Count);
        var typed = Assert.Single(entries, entry => entry.Id == "typed").Properties;
        Assert.Equal(9_007_199_254_740_993L, Assert.IsType<long>(typed["Year"]));
        var details = Assert.IsType<Dictionary<string, object?>>(typed["Details"]);
        Assert.Equal(1L, Assert.IsType<long>(details["I"]));
        Assert.Equal(2L, Assert.IsType<long>(details["i"]));
        Assert.Equal(new object?[] { true, null }, Assert.IsType<List<object?>>(details["tags"]));
        Assert.Equal("{\"looks\":true}", Assert.IsType<string>(typed["Note"]));
        Assert.Null(typed["Null"]);
        Assert.Equal("stored", typed["StatusName"]);
        Assert.Equal("2026", Assert.IsType<string>(Assert.Single(entries, entry => entry.Id == "xml").Properties["Year"]));
    }

    private static async Task WriteCatalogAsync(string path, params string[] records)
    {
        await using var stream = File.Create(path);
        await using var compressed = new DeflateStream(stream, CompressionLevel.Optimal);
        await using var writer = new StreamWriter(compressed);
        await writer.WriteLineAsync("# format: skycd-nf 1.0");
        foreach (var record in records)
        {
            await writer.WriteLineAsync(record);
        }
    }
}

using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class TypedJsonCatalogHostTests
{
    private const string JsonFormat = "skycd-json";
    private const string AscdFormat = "legacy-ascd";
    private const string Modified = "2026-12-10T02:45:37+02:00";
    private const string ProtectedValue = "skycd:protected:v1:LockedFixtureValue";

    [Fact]
    public async Task ExportUsesRealTypedJsonWriterAndKeepsJsonV1Metadata()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.json");
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        Assert.IsAssignableFrom<IFileExporter>(formats.GetWriterForFormat(JsonFormat));

        await new CatalogSaveService(formats).ExportAsync(target, JsonFormat, CreateEntries(), [],
            tagDefinitions: [CreateTag()], locationDefinitions: [CreateLocation()]);

        await AssertJsonV1Async(target);
    }

    [Fact]
    public async Task SaveContinuesToRejectTheExportOnlyJsonWriter()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("catalog.json", "do not replace");
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        Assert.DoesNotContain(formats.GetCatalogSaveFormats(), format => format.FormatId == JsonFormat);

        await Assert.ThrowsAsync<UnsupportedFileFormatException>(() => new CatalogSaveService(formats)
            .SaveAsync(target, CreateEntries(), [], null, selectedFormatId: JsonFormat));

        Assert.Equal("do not replace", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task ConversionFromSavedAscdUsesRealTypedJsonWriter()
    {
        using var workspace = new TestWorkspace();
        var source = workspace.GetPath("source.ascd");
        var target = workspace.GetPath("converted.json");
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader(), new JsonCatalogPlugin()]);
        Assert.IsAssignableFrom<IFileExporter>(formats.GetWriterForFormat(JsonFormat));
        Assert.True(await new CatalogSaveService(formats).SaveAsync(source, CreateEntries(), [],
            _ => Task.FromResult(true), selectedFormatId: AscdFormat,
            tagDefinitions: [CreateTag()], locationDefinitions: [CreateLocation()]));

        var result = await new CatalogConversion(formats)
            .ConvertAsync(source, target, AscdFormat, JsonFormat, overwrite: false, CancellationToken.None);

        Assert.Equal(AscdFormat, result.InputFormatId);
        Assert.Equal(JsonFormat, result.OutputFormatId);
        await AssertJsonV1Async(target, expectSyntheticRoot: true);
    }

    private static TagDocument CreateTag() => new() { Id = "favorite", Name = "Favorite" };

    private static LocationDocument CreateLocation() => new() { Id = "shelf", Name = "Shelf" };

    private static CatalogDocument[] CreateEntries() =>
    [
        new() { Id = "root", Name = "Source folder", Type = CatalogDocumentType.Folder },
        new()
        {
            Id = "track", Name = "Track", ParentId = "root", Type = CatalogDocumentType.File,
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [KnownPropertyKeys.LastWriteTime] = Modified,
                ["Reading"] = true,
                ["reading"] = 42,
                ["SkyCD.InternetSource.EncryptedConnection"] = ProtectedValue,
                ["Tags"] = new[] { "favorite" },
                ["LocationId"] = "shelf"
            })
        }
    ];

    private static async Task AssertJsonV1Async(string path, bool expectSyntheticRoot = false)
    {
        await using var stream = File.OpenRead(path);
        using var output = await JsonDocument.ParseAsync(stream);
        var envelope = output.RootElement;
        Assert.Equal("skycd.catalog.v1", envelope.GetProperty("schemaVersion").GetString());
        var payload = envelope.GetProperty("payload");
        Assert.Equal("favorite", Assert.Single(payload.GetProperty("tagDefinitions").EnumerateArray())
            .GetProperty("id").GetString());
        Assert.Equal("shelf", Assert.Single(payload.GetProperty("locationDefinitions").EnumerateArray())
            .GetProperty("id").GetString());
        var nodes = payload.GetProperty("nodes").EnumerateArray().ToArray();
        Assert.Equal(expectSyntheticRoot ? 3 : 2, nodes.Length);
        if (expectSyntheticRoot)
        {
            Assert.Contains(nodes, node => node.GetProperty("id").GetString() == "library");
        }
        var track = Assert.Single(nodes, node => node.GetProperty("id").GetString() == "track");
        Assert.Equal("root", track.GetProperty("parentId").GetString());
        Assert.Equal(Modified, track.GetProperty("modified").GetString());
        var properties = track.GetProperty("properties");
        Assert.Equal(Modified, properties.GetProperty(KnownPropertyKeys.LastWriteTime).GetString());
        Assert.True(properties.GetProperty("Reading").GetBoolean());
        Assert.Equal(42, properties.GetProperty("reading").GetInt32());
        Assert.True(properties.TryGetProperty(InternetSourceRefreshSettings.EncryptedConnectionKey, out var protection));
        Assert.Equal(ProtectedValue, protection.GetString());
        Assert.False(properties.TryGetProperty("SkyCD.InternetSource.EncryptedConnection", out _));
    }
}

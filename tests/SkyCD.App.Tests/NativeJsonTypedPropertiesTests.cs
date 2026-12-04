using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class NativeJsonTypedPropertiesTests
{
    private const string FormatId = "skycd-json";

    [Fact]
    public async Task DesktopImportKeepsBothMixedNativePathAndStructuredRecords()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("mixed.json", """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"id":"archive","name":"Real.zip","kind":"File","fullPath":"Scaffold/Archive.zip",
               "properties":{"Source":"structured"}},
              {"id":"implicit","fullPath":"Scaffold/Archive.zip/child.txt","kind":"File",
               "status":"wrapper","properties":{"statusname":"custom","Rating":"","rating":"4"}},
              {"id":"explicit","parentId":"archive","fullPath":"Elsewhere/manual.txt","kind":"File",
               "properties":{"Count":42}},
              {"id":"named","name":"Named child","parentId":"archive","kind":"File","properties":{"Flag":true}},
              {"id":"independent","fullPath":"Needed/standalone.txt","kind":"File","properties":{"Null":null}}
            ]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var reopened = await LoadExplicitJsonAsync(formats, path,
            (payload, resolved, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved,
                () => throw new InvalidOperationException("The fixture should not lose values.")), new Progress<int>());
        var archive = Assert.Single(reopened, row => row.Id == "archive");
        Assert.Equal("Real.zip", archive.Name);
        Assert.Equal(3L, archive.ChildrenCount);
        Assert.Equal("structured", archive.Properties["Source"]);
        var child = Assert.Single(reopened, row => row.Id == "implicit");
        Assert.Equal(archive.Id, child.ParentId);
        Assert.Equal("custom", child.Properties["statusname"]);
        Assert.Equal("wrapper", child.Properties["StatusName"]);
        Assert.Equal("", child.Properties["Rating"]);
        Assert.Equal("4", child.Properties["rating"]);
        var explicitChild = Assert.Single(reopened, row => row.Id == "explicit");
        Assert.Equal(archive.Id, explicitChild.ParentId);
        Assert.Equal(42L, Assert.IsType<long>(explicitChild.Properties["Count"]));
        Assert.Equal(archive.Id, Assert.Single(reopened, row => row.Id == "named").ParentId);
        var independent = Assert.Single(reopened, row => row.Id == "independent");
        Assert.Equal(Assert.Single(reopened, row => row.Name == "Needed").Id, independent.ParentId);
        Assert.True(independent.Properties.ContainsKey("Null"));
        Assert.Null(independent.Properties["Null"]);
        Assert.DoesNotContain(reopened, row => row.Name is "Scaffold" or "Elsewhere");
    }

    [Fact]
    public async Task DesktopImportRejectsACycleThroughAProjectedNativePathAnchor()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("cycle.json", """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"id":"folder","name":"Folder","parentId":"child","kind":"Folder","fullPath":"Folder"},
              {"id":"child","fullPath":"Folder/child.txt","kind":"File"},
              {"id":"outside","name":"Outside"}
            ]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        await Assert.ThrowsAsync<UnrepresentableNativeJsonPathException>(() =>
            LoadExplicitJsonAsync(formats, path,
                (payload, resolved, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved, () => { }),
                new Progress<int>()));
    }

    [Theory]
    [InlineData("""{"fullPath":"Folder","kind":"File","properties":{"Tag":true}}""",
        """{"fullPath":"Folder/leaf.txt","kind":"File"}""")]
    [InlineData("""{"fullPath":"Folder","kind":"File","properties":{"Tag":true}}""",
        """{"fullPath":" Folder /leaf.txt","kind":"File"}""")]
    public async Task DesktopImportRejectsAmbiguousPathStructureBeforeReturningPartialCatalog(
        string first, string second)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("ambiguous.json", $$$"""
            {"schemaVersion":"skycd.catalog.v1","payload":[{{{first}}},{{{second}}}]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var finishedExtraction = false;
        await Assert.ThrowsAsync<UnrepresentableNativeJsonPathException>(() =>
            LoadExplicitJsonAsync(formats, path, (payload, resolved, _) =>
            {
                var entries = Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved, () => { });
                finishedExtraction = true;
                return entries;
            }, new Progress<int>()));
        Assert.False(finishedExtraction);
    }

    [Fact]
    public async Task DesktopImportKeepsExactPropertiesOnAllFullPathTerminals()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("path-catalog.json", """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"fullPath":" Branch /asset.txt","kind":"File","size":12,"status":"wrapper","icon":"wrapper icon",
               "properties":{"statusname":"alias","icon":"custom icon","Count":42}},
              {"fullPath":"Branch","kind":"Folder","properties":{"Tag":true}}
            ]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var reopened = await LoadExplicitJsonAsync(formats, path,
            (payload, resolved, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved,
                () => throw new InvalidOperationException("The fixture should not lose values.")), new Progress<int>());
        var branch = Assert.Single(reopened, row => row.Name == "Branch");
        var file = Assert.Single(reopened, row => row.Name == "asset.txt");
        Assert.Equal(branch.Id, file.ParentId);
        Assert.Equal(true, branch.Properties["Tag"]);
        Assert.Equal("wrapper", file.Properties["StatusName"]);
        Assert.Equal("alias", file.Properties["statusname"]);
        Assert.Equal("wrapper icon", file.Properties["Icon"]);
        Assert.Equal("custom icon", file.Properties["icon"]);
        Assert.Equal(42L, Assert.IsType<long>(file.Properties["Count"]));
        Assert.Equal("wrapper", file.Status);
    }

    [Fact]
    public async Task DesktopImportRejectsPathAliasesThatCouldDropExactProperties()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("path-alias.json", """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"fullPath":"Branch/asset.txt","kind":"File","size":12},
              {"fullPath":"branch/asset.txt","kind":"File","properties":{"Tag":true}}
            ]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        await Assert.ThrowsAsync<DuplicateNativeJsonPathException>(() =>
            LoadExplicitJsonAsync(formats, path,
                (payload, resolved, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved, () => { }),
                new Progress<int>()));
    }

    [Fact]
    public async Task DesktopImport_ReportsUnrepresentableNativeJsonNumbersAndRetainsTheirText()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [{
                "id": "entry", "name": "Entry",
                "properties": {
                  "Rounded": 0.1234567890123456789012345,
                  "Underflow": 1e-400,
                  "Duplicate nested keys": {"x":1,"x":2},
                  "Equivalent exponent": 1.25e-1
                }
              }]
            }
            """);
        var warnings = 0;
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var entry = Assert.Single(await LoadExplicitJsonAsync(formats, path,
            (payload, formatId, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, formatId,
                () => warnings++), new Progress<int>()));

        Assert.Equal(3, warnings);
        Assert.Equal("0.1234567890123456789012345", entry.Properties["Rounded"]);
        Assert.Equal("1e-400", entry.Properties["Underflow"]);
        Assert.Equal("""{"x":1,"x":2}""", entry.Properties["Duplicate nested keys"]);
        Assert.Equal(0.125, entry.Properties["Equivalent exponent"]);
    }

    [Theory]
    [InlineData("en-US", "Name", "Name")]
    public async Task DesktopImport_RejectsDuplicateNativeJsonPropertyNames(
        string cultureName, string first, string second)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", $$$"""
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"id":"entry","name":"Entry","properties":{"{{{first}}}":"first","{{{second}}}":"second"}}
            ]}
            """);
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            await Assert.ThrowsAsync<DuplicateNativeJsonPropertyException>(() =>
                LoadExplicitJsonAsync(formats, path,
                    (payload, formatId, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, formatId,
                        () => throw new InvalidOperationException("The import must fail instead of substituting text.")),
                    new Progress<int>()));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task DesktopImport_PreservesNegativeZeroAndExactIntegralDecimalAndExponentTokens()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"id":"entry","name":"Entry","properties":{
                "Negative zero":-0,
                "Negative zero exponent":-0.00e4,
                "Signed decimal":9007199254740993.0,
                "Signed exponent":-9.223372036854775808e18,
                "Unsigned exponent":1.8446744073709551615e19,
                "Underflow":-1e-400,
                "Rounded to integer":9007199254740993.0000000000000000000000001
              }}
            ]}
            """);
        var warnings = 0;
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var entry = Assert.Single(await LoadExplicitJsonAsync(formats, path,
            (payload, formatId, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, formatId,
                () => warnings++), new Progress<int>()));

        Assert.Equal(2, warnings);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(Assert.IsType<double>(entry.Properties["Negative zero"])));
        Assert.Equal(long.MinValue,
            BitConverter.DoubleToInt64Bits(Assert.IsType<double>(entry.Properties["Negative zero exponent"])));
        Assert.Equal(9007199254740993L, Assert.IsType<long>(entry.Properties["Signed decimal"]));
        Assert.Equal(long.MinValue, Assert.IsType<long>(entry.Properties["Signed exponent"]));
        Assert.Equal(ulong.MaxValue, Assert.IsType<ulong>(entry.Properties["Unsigned exponent"]));
        Assert.Equal("-1e-400", entry.Properties["Underflow"]);
        Assert.Equal("9007199254740993.0000000000000000000000001", entry.Properties["Rounded to integer"]);

        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("fresh-profile"));
        var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
        repository.Save(entry.Id, entry);
        var persisted = Assert.Single(repository.GetAll());
        Assert.Equal(long.MinValue,
            BitConverter.DoubleToInt64Bits(Assert.IsType<double>(persisted.Properties["Negative zero"])));
    }

    [Fact]
    public void DesktopImport_KeepsOtherJsonFormatPayloadsOnTheExistingPath()
    {
        using var document = JsonDocument.Parse("""
            [{"id":"entry","name":"Entry","properties":{"Year":2026,"Items":[1],"Missing":null}}]
            """);
        var entry = Assert.Single(Views.MainWindow.ExtractCatalogEntriesForFormat(document.RootElement,
            "third-party", () => throw new InvalidOperationException("The native conversion must not run.")));

        Assert.Equal("2026", entry.Properties["Year"]);
        Assert.Equal("[1]", entry.Properties["Items"]);
        Assert.Equal("null", entry.Properties["Missing"]);
    }

    [Fact]
    public void StructuredPropertiesDisplayAsJsonAndRetainTheirTypesWhenUnchanged()
    {
        const string text = """[{"width":7},null]""";
        var value = new List<object?> { new Dictionary<string, object?> { ["width"] = 7L }, null };
        var entry = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection { ["Dimensions"] = value }
        };
        var projected = CatalogApiAdapter.Project(entry, new Dictionary<string, CatalogDocument>());
        Assert.Equal(text, projected.Properties["Dimensions"]);

        using var dialog = new PropertiesDialogViewModel("entry", "Entry", "icon", string.Empty, entry.Properties);
        dialog.ApplyCustomPropertyDefaults([new CustomPropertyDocument { Name = "Dimensions", DefaultValue = "" }]);
        Assert.Equal(text, dialog.InfoProperties["Dimensions"]);
        Assert.Equal(text, Assert.Single(dialog.CustomProperties).DefaultValue);
        Assert.Same(value, dialog.GetProperties()["Dimensions"]);
    }

    [Fact]
    public void StructuredPropertyDisplayFallsBackWhenSerializationFails()
    {
        var value = new List<object?> { double.NaN };
        var entry = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection { ["Numbers"] = value }
        };

        var projected = CatalogApiAdapter.Project(entry, new Dictionary<string, CatalogDocument>());

        Assert.Equal(value.ToString(), projected.Properties["Numbers"]);
    }

    private static async Task<T> LoadExplicitJsonAsync<T>(FileFormatManager formats, string path,
        Func<object?, string, IProgress<int>, T> import, IProgress<int> progress)
    {
        await using var source = File.OpenRead(path);
        var result = await formats.ReadAsync(new FileFormatReadRequest { FormatId = FormatId, Source = source });
        return import(result.Payload, FormatId, progress);
    }
}

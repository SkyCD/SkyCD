using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.SDK.FileFormats.DataLoss;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Database.Catalog.Properties.Security;

using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed partial class NativeAscdCatalogStreamTests
{
    [Fact]
    public async Task NativeCatalogKeepsObjectFieldsProtectedAfterSaveAndReload()
    {
        const string property = "portable_data";
        const string password = "catalog password";
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(database);
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()],
            secretPropertyProviders: [new ProtectedObjectFields()], protectionPassword: () => password);
        var file = workspace.GetPath("protected.ascd");
        CatalogDocument[] documents =
        [
            new()
            {
                Id = "entry",
                Name = "Entry",
                Type = CatalogDocumentType.File,
                Properties = new PropertiesCollection
                {
                    [property] = new Dictionary<string, object?>
                    {
                        ["date"] = "2026-12-16",
                        ["private"] = new Dictionary<string, object?> { ["note"] = "private content" }
                    }
                }
            }
        ];

        Assert.True(await new CatalogSaveService(formats).SaveAsync(file, documents, new FileFormatDataLossCollection(),
            _ => Task.FromResult(true), selectedFormatId: "advanced-skycd"));
        var record = Assert.Single(await LoadAsync(formats, file, repositories));
        var stored = record.Properties[property];
        Assert.True(CatalogPropertyProtection.ContainsEncryptedField(property, stored));
        Assert.False(CatalogPropertyProtection.CanUnlock([new(property, stored)], "wrong password"));
        Assert.True(CatalogPropertyProtection.CanUnlock([new(property, stored)], password));
    }

    private sealed class ProtectedObjectFields : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => ["portable_data.private"];
    }

    [Fact]
    public async Task HostSaveAndLoad_RoundTripsRecordTreeAndCatalogLocationsThroughNativeCodec()
    {
        const string protectedValue = "skycd:protected:v1:already-protected";
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(database);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());

        var native = LegacyAscdReaderFixture.CreateReader();
        Assert.IsAssignableFrom<IFileReaderCapability>(native);
        Assert.IsAssignableFrom<IFileWriterCapability>(native);
        var formats = new FileFormatManager([native]);
        var file = workspace.GetPath("catalog.ascd");
        var tag = new { Id = "photos", Name = "Photos VALUES (2026)" };
        CatalogDocument[] documents =
        [
            new()
            {
                Id = "source",
                Name = "Capture",
                Type = CatalogDocumentType.Folder,
                ChildrenCount = 1,
                ContentsState = CatalogContentsState.Incomplete,
                Properties = new PropertiesCollection
                {
                    [KnownPropertyKeys.LiveSourceType] = "test.capture",
                    [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
                    {
                        ["endpoint"] = "https://example.test/stream",
                        ["password"] = protectedValue
                    },
                    ["Serial number"] = protectedValue
                }
            },
            new()
            {
                Id = "photo",
                ParentId = "source",
                Name = "Photo.jpg",
                Type = CatalogDocumentType.File,
                Size = 24,
                Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["Rating"] = "Upper",
                    ["rating"] = false,
                    ["skycd.catalog_tag_ids"] = new List<string> { tag.Id },
                    ["skycd.item_location"] = new Dictionary<string, object?>
                    {
                        ["sourceId"] = "room"
                    }
                })
            }
        ];
        var scope = CatalogScopeDataService.Collect([]);
        var catalogProperties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["skycd.tag_definitions"] = new[] { new { id = tag.Id, name = tag.Name } },
            ["locationDefinitions"] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = "room",
                    ["name"] = "Archive room",
                    ["isGeographic"] = false,
                    ["floor"] = "2"
                }
            }
        });

        Assert.True(await new CatalogSaveService(formats).SaveAsync(file, documents, scope,
            preview =>
            {
                Assert.Equal(1, preview.Items.CustomReasonCounts.Values.Single(count => count > 0));
                return Task.FromResult(true);
            }, selectedFormatId: "advanced-skycd", catalogProperties: catalogProperties));

        var content = await ReadCompressedAsync(file);
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r')).ToArray();
        var metadataLine = Assert.Single(lines, line => line.StartsWith("# skycd.metadata ", StringComparison.Ordinal));
        using (var metadata = JsonDocument.Parse(metadataLine["# skycd.metadata ".Length..]))
        {
            var definition = Assert.Single(metadata.RootElement.GetProperty("locationDefinitions").EnumerateArray());
            Assert.Equal("room", definition.GetProperty("id").GetString());
            Assert.Equal("Archive room", definition.GetProperty("name").GetString());
            Assert.Equal("2", definition.GetProperty("floor").GetString());
        }

        var rowLine = Assert.Single(lines, line => line.Contains("\"id\":\"photo\"", StringComparison.Ordinal));
        using (var row = JsonDocument.Parse(rowLine))
        {
            var properties = row.RootElement.GetProperty("properties");
            Assert.Equal("room", properties.GetProperty("skycd.item_location").GetProperty("sourceId").GetString());
            Assert.False(properties.TryGetProperty("LocationId", out _));
        }

        var loaded = await LoadAsync(formats, file, repositories);
        Assert.Equal(2, loaded.Count);
        var source = catalog.Get("source");
        Assert.NotNull(source);
        Assert.Equal(CatalogDocumentType.Folder, source.Type);
        Assert.Equal(CatalogContentsState.Incomplete, source.ContentsState);
        Assert.Equal(1L, source.ChildrenCount);
        Assert.Equal("test.capture", source.Properties[KnownPropertyKeys.LiveSourceType]);
        var configuration = CatalogItemProjection.ReadSourceConfigurationFields(source);
        Assert.Equal("https://example.test/stream", configuration["endpoint"]);
        Assert.Equal(protectedValue, configuration["password"]);
        Assert.Equal(protectedValue, source.Properties["Serial number"]);
        Assert.True(CatalogPropertyProtection.IsEncrypted(source.Properties["Serial number"]));
        var photo = catalog.Get("photo");
        Assert.NotNull(photo);
        Assert.Equal("source", photo.ParentId);
        Assert.Equal(24L, photo.Size);
        Assert.Equal("Upper", photo.Properties["Rating"]);
        Assert.False(Assert.IsType<bool>(photo.Properties["rating"]));
        var location = Assert.IsType<Dictionary<string, object?>>(photo.Properties["skycd.item_location"]);
        Assert.Equal("room", location["sourceId"]);
        Assert.False(photo.Properties.ContainsKey("LocationId"));
        Assert.Equal(tag.Id, Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(photo.Properties["skycd.catalog_tag_ids"])));
        var storedProperties = ((CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>())
            .ReadProperties();
        var definitions = Assert.IsAssignableFrom<IEnumerable<object?>>(
            CatalogItemProjection.NormalizeStorageContainers(storedProperties["locationDefinitions"], 0));
        var storedDefinition = Assert.IsType<Dictionary<string, object?>>(Assert.Single(definitions));
        Assert.Equal("room", storedDefinition["id"]);
        Assert.Equal("Archive room", storedDefinition["name"]);
        Assert.Equal("2", storedDefinition["floor"]);
    }

    [Fact]
    public async Task HostLoad_LeavesExistingCatalogAndTagsWhenNativeIteratorFails()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(database);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        catalog.Save("original", new CatalogDocument { Id = "original", Name = "Original" });
        var properties = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        properties.Replace(new PropertiesCollection { ["skycd.tag_definitions"] = "original-tag" });
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
        var path = workspace.GetPath("malformed.ascd");
        const string text = """
            # format: skycd-nf 2.0
            {"id":"first","name":"First","type":"File","properties":{}}
            # skycd.metadata {"skycd.tag_definitions":[{"id":"new-tag","name":"New tag"}]}
            {"id":"invalid","name":
            """;
        await WriteCompressedAsync(path, text);

        var error = await Assert.ThrowsAsync<FileFormatReadFailedException>(() => LoadAsync(formats, path, repositories));

        Assert.Contains("Line 4", error.Message);
        Assert.IsType<InvalidDataException>(error.InnerException);
        Assert.Equal("original", Assert.Single(catalog.GetAll()).Id);
        Assert.Equal("original-tag", properties.ReadProperties()["skycd.tag_definitions"]);
    }

    private static Task<IReadOnlyList<CatalogDocument>> LoadAsync(
        FileFormatManager formats, string path, RepositoryManager repositories) =>
        new CatalogLoadService(formats).LoadWithFormatAsync(path, (payload, formatId, progress) =>
        {
            var typed = Assert.IsType<CatalogFileImport>(payload);
            return CatalogImport.ReplaceContents(repositories, typed, formatId,
                () => throw new InvalidOperationException("The test properties must retain their types."), progress);
        }, new Progress<int>());

    private static async Task<string> ReadCompressedAsync(string path)
    {
        await using var source = File.OpenRead(path);
        await using var decompressed = new DeflateStream(source, CompressionMode.Decompress);
        using var reader = new StreamReader(decompressed);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteCompressedAsync(string path, string content)
    {
        await using var target = File.Create(path);
        await using var compressed = new DeflateStream(target, CompressionMode.Compress);
        await using var writer = new StreamWriter(compressed);
        await writer.WriteAsync(content);
    }
}

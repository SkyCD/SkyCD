using SkyCD.Core.Catalog;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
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

        Assert.True(await new CatalogSaveService(formats).SaveAsync(file, documents, [],
            _ => Task.FromResult(true), selectedFormatId: "legacy-ascd"));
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
    public async Task HostSaveAndLoad_RoundTripsRecordTreeAndPluginMetadataThroughNativeCodec()
    {
        const string protectedValue = "skycd:protected:v1:already-protected";
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(database);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var tags = Assert.IsType<TagDocumentRepository>(repositories.For<TagDocument>());
        tags.Save("old-tag", new TagDocument { Id = "old-tag", Name = "Old tag" });

        var native = LegacyAscdReaderFixture.CreateReader();
        Assert.IsAssignableFrom<IFileReader>(native);
        Assert.IsAssignableFrom<IFileWriter>(native);
        var formats = new FileFormatManager([native]);
        var file = workspace.GetPath("catalog.ascd");
        var tag = new TagDocument { Id = "photos", Name = "Photos VALUES (2026)" };
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["locationDefinitions"] = new[]
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = "room",
                    ["name"] = "Archive room",
                    ["floor"] = "2"
                }
            }
        };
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
                    ["Tags"] = new List<string> { tag.Id },
                    ["skycd.item_location"] = new Dictionary<string, object?>
                    {
                        ["sourceId"] = "room",
                        ["name"] = "Archive room"
                    }
                })
            }
        ];
        var scope = CatalogScopeDataService.Collect([], [], [tag], []);

        Assert.True(await new CatalogSaveService(formats).SaveAsync(file, documents, scope,
            preview =>
            {
                Assert.Equal("propertyNameOlderReaderCompatibility", Assert.Single(preview.Items).Name);
                return Task.FromResult(true);
            }, selectedFormatId: "legacy-ascd", tagDefinitions: [tag], catalogMetadata: metadata));

        var loaded = await LoadAsync(formats, file, repositories);
        Assert.Equal(2, loaded.Count);
        var source = catalog.Get("source");
        Assert.NotNull(source);
        Assert.Equal(CatalogDocumentType.Folder, source.Type);
        Assert.Equal(CatalogContentsState.Incomplete, source.ContentsState);
        Assert.Equal(1L, source.ChildrenCount);
        Assert.Equal("test.capture", source.Properties[KnownPropertyKeys.LiveSourceType]);
        var configuration = CatalogRecordProjection.ReadSourceConfigurationFields(source);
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
        var assignment = Assert.IsType<Dictionary<string, object?>>(
            CatalogRecordProjection.NormalizeStorageContainers(photo.Properties["skycd.item_location"], 0));
        Assert.Equal("room", assignment["sourceId"]);
        Assert.Equal("Archive room", assignment["name"]);
        Assert.Equal(tag.Id, Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(photo.Properties["Tags"])));
        Assert.Equal(tag.Name, Assert.Single(tags.GetAll()).Name);

        var imported = await CatalogFileImport.ReadAsync(formats.ReadCatalog(file, "legacy-ascd"),
            System.Threading.CancellationToken.None);
        var definition = Assert.Single(imported.Sections["locationDefinitions"].EnumerateArray());
        Assert.Equal("room", definition.GetProperty("id").GetString());
        Assert.Equal("2", definition.GetProperty("floor").GetString());
    }

    [Fact]
    public async Task HostLoad_LeavesExistingCatalogAndTagsWhenNativeIteratorFails()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(database);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var tags = Assert.IsType<TagDocumentRepository>(repositories.For<TagDocument>());
        catalog.Save("original", new CatalogDocument { Id = "original", Name = "Original" });
        tags.Save("original-tag", new TagDocument { Id = "original-tag", Name = "Original tag" });
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
        var path = workspace.GetPath("malformed.ascd");
        const string text = """
            # format: skycd-nf 2.0
            {"id":"first","name":"First","type":"File","properties":{}}
            # skycd.metadata {"tagDefinitions":[{"id":"new-tag","name":"New tag"}]}
            {"id":"invalid","name":
            """;
        await WriteCompressedAsync(path, text);

        var error = await Assert.ThrowsAsync<FileFormatReadFailedException>(() => LoadAsync(formats, path, repositories));

        Assert.Contains("Line 4", error.Message);
        Assert.IsType<InvalidDataException>(error.InnerException);
        Assert.Equal("original", Assert.Single(catalog.GetAll()).Id);
        Assert.Equal("original-tag", Assert.Single(tags.GetAll()).Id);
    }

    private static Task<IReadOnlyList<CatalogDocument>> LoadAsync(
        FileFormatManager formats, string path, RepositoryManager repositories) =>
        new CatalogLoadService(formats).LoadWithFormatAsync(path, (payload, formatId, progress) =>
        {
            var typed = Assert.IsType<CatalogFileImport>(payload);
            return CatalogImport.ReplaceContents(repositories, typed, formatId,
                () => throw new InvalidOperationException("The test properties must retain their types."), progress);
        }, new Progress<int>());

    private static async Task WriteCompressedAsync(string path, string content)
    {
        await using var target = File.Create(path);
        await using var compressed = new DeflateStream(target, CompressionMode.Compress);
        await using var writer = new StreamWriter(compressed);
        await writer.WriteAsync(content);
    }
}

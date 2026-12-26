
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;

using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Core.Tests;

public sealed class ProtectedFileFormatPropertyTests
{
    private const string SecretName = "example.session";
    private const string Secret = "sample-session-value";

    [Fact]
    public async Task ExportUsesSnapshotPasswordWithoutAllowingTheWriterToDecrypt()
    {
        var encryption = EncryptedPropertyService.Instance;
        var writer = new JsonFileFormat(encryption);
        var manager = new FileFormatManager([writer], secretPropertyProviders: [new PropertyProvider()],
            protectionPassword: () => "later active catalog password");
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.json");
        await manager.WriteCatalogPartAsync("test", path, Records(CreateRecord(Secret)), "snapshot password");

        Assert.True(encryption.IsPropertyEncrypted(writer.ValueVisibleDuringWrite));
        Assert.Equal(Secret, await ReadAsync(CreateManager("snapshot password"), path));
    }

    [Fact]
    public async Task DeclaredPropertyCanBeReadWithTheSamePasswordOnAnotherManager()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.json");
        var record = CreateRecord(Secret);
        var writer = CreateManager("catalog password");
        await writer.WriteCatalogAsync("test", path, Records(record));

        var serialized = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain(Secret, serialized);
        Assert.Contains("public title", serialized);
        Assert.Equal(Secret, record.Properties[SecretName]);

        var unlocked = await ReadAsync(CreateManager("catalog password"), path);
        Assert.Equal(Secret, unlocked);
        var locked = await ReadAsync(CreateManager("wrong password"), path);
        Assert.True(EncryptedPropertyService.Instance.IsPropertyEncrypted(locked));

        var savedWhileLocked = workspace.GetPath("locked.json");
        await CreateManager(null).WriteCatalogAsync("test", savedWhileLocked, Records(CreateRecord(locked)));
        Assert.Equal(Secret, await ReadAsync(CreateManager("catalog password"), savedWhileLocked));
    }

    [Fact]
    public async Task SavingAPlaintextSecretWithoutPasswordFailsBeforeWriting()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.json");
        await Assert.ThrowsAsync<CatalogProtectionPasswordRequiredException>(() =>
            CreateManager(null).WriteCatalogAsync("test", path, Records(CreateRecord(Secret))));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void RotationReencryptsUnlockedPropertiesWithoutTheirDeclaringPlugin()
    {
        var encryption = EncryptedPropertyService.Instance;
        var declared = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { SecretName };
        object? original;
        using (encryption.Begin("old password", declared))
        {
            original = encryption.Prepare(SecretName, Secret);
        }

        object? rotated;
        using (encryption.Begin("new password", new HashSet<string>(), "old password"))
        {
            rotated = encryption.Prepare(SecretName, original);
        }

        Assert.NotEqual(original, rotated);
        using (encryption.Begin("old password", declared))
        {
            Assert.Same(rotated, encryption.Parse(SecretName, rotated));
        }

        using (encryption.Begin("new password", declared))
        {
            Assert.Equal(Secret, encryption.Parse(SecretName, rotated));
        }
    }

    [Fact]
    public void ProtectingAnObjectKeepsPublicFieldsReadableAndPrivateFieldsPortable()
    {
        const string property = "portable_data";
        const string privateField = property + ".private";
        var encryption = EncryptedPropertyService.Instance;
        var declared = new HashSet<string> { privateField };
        var original = JsonSerializer.SerializeToElement(new { date = "2026-12-16", @private = Secret });
        JsonElement stored;
        using (encryption.Begin("catalog password", declared))
        {
            stored = JsonSerializer.SerializeToElement(encryption.PrepareCatalogProperty(property, original));
        }

        Assert.Equal("2026-12-16", stored.GetProperty("date").GetString());
        Assert.DoesNotContain(Secret, stored.GetRawText());
        Assert.False(CatalogPropertyProtection.CanUnlock([new(property, stored)], "other password"));
        Assert.True(CatalogPropertyProtection.CanUnlock([new(property, stored)], "catalog password"));
        using (encryption.Begin("catalog password", declared))
        {
            Assert.Equal(Secret, encryption.Parse(privateField, stored.GetProperty("private").GetString()));
        }
    }

    [Fact]
    public void ProtectingLiveSourceConfigurationEncryptsNestedModelFields()
    {
        const string property = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.LiveSourceConfiguration;
        const string secretPath = property + ".connection.password";
        var encryption = EncryptedPropertyService.Instance;
        var declared = new HashSet<string> { secretPath };
        var configuration = new TestProtectedLiveSourceConfiguration
        {
            Connection = new TestConnection("example.test", Secret)
        };
        JsonElement stored;
        using (encryption.Begin("catalog password", declared))
        {
            stored = JsonSerializer.SerializeToElement(encryption.PrepareCatalogProperty(property, configuration));
        }

        Assert.Equal("example.test", stored.GetProperty("connection").GetProperty("host").GetString());
        Assert.DoesNotContain(Secret, stored.GetRawText());
        Assert.False(CatalogPropertyProtection.CanUnlock([new(property, stored)], "wrong password"));
        Assert.True(CatalogPropertyProtection.CanUnlock([new(property, stored)], "catalog password"));
        using (encryption.Begin("catalog password", declared))
        {
            Assert.Equal(Secret, encryption.Parse(secretPath, stored.GetProperty("connection").GetProperty("password").GetString()));
        }
    }

    private sealed class TestProtectedLiveSourceConfiguration : SkyCD.SDK.Sources.Live.Configuration.ILiveSourceConfigurationModel
    {
        public bool IsEnabled { get; init; } = true;
        public required TestConnection Connection { get; init; }
    }

    private sealed record TestConnection(string Host, string Password);

    [Fact]
    public void ProtectingAnObjectWithRepeatedMemberNamesProtectsTheLastValue()
    {
        const string property = "portable_data";
        const string privateField = property + ".private";
        var encryption = EncryptedPropertyService.Instance;
        var declared = new HashSet<string> { privateField };
        using var original = JsonDocument.Parse(
            $$"""{ "date": "2026-12-16", "private": "discarded", "private": "{{Secret}}" }""");
        JsonElement stored;
        using (encryption.Begin("catalog password", declared))
        {
            stored = JsonSerializer.SerializeToElement(
                encryption.PrepareCatalogProperty(property, original.RootElement));
        }

        Assert.Equal("2026-12-16", stored.GetProperty("date").GetString());
        Assert.DoesNotContain("discarded", stored.GetRawText());
        Assert.DoesNotContain(Secret, stored.GetRawText());
        using (encryption.Begin("catalog password", declared))
        {
            Assert.Equal(Secret, encryption.Parse(privateField, stored.GetProperty("private").GetString()));
        }
    }

    private static FileFormatManager CreateManager(string? password) =>
        new([new JsonFileFormat(EncryptedPropertyService.Instance)], secretPropertyProviders: [new PropertyProvider()],
            protectionPassword: () => password);

    private static CatalogItem CreateRecord(object? value) =>
        new("item", "Item", CatalogItemKind.File)
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { [SecretName] = value, ["title"] = "public title" }
        };

    private static ICatalog Records(CatalogItem record) =>
        new CatalogItemCollection([record]);

    private static async Task<object?> ReadAsync(FileFormatManager manager, string path)
    {
        using var catalog = await manager.ReadCatalog(path, "test");
        var item = await catalog.Items.GetAll().SingleAsync();
        return item.Properties[SecretName];
    }

    private sealed class PropertyProvider : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [SecretName];
    }

    private sealed class JsonFileFormat(IEncryptedPropertyService encryption) : IFileReaderCapability, IFileWriterCapability
    {
        public object? ValueVisibleDuringWrite { get; private set; }

        public FileFormatDescriptor SupportedFormat { get; } = new("test", "Test", [".json"], [], true, true);

        public async Task ReadAsync(string sourcePath, ICatalog catalog,
            CancellationToken cancellationToken)
        {
            await using var source = File.OpenRead(sourcePath);
            using var json = await JsonDocument.ParseAsync(source, cancellationToken: cancellationToken);
            var serialized = json.RootElement.GetProperty(SecretName).GetString();
            var record = CreateRecord(encryption.Parse(SecretName, serialized));
            await catalog.Items.ReplaceAsync(ReadRecordsAsync(record), cancellationToken).ConfigureAwait(false);
        }

        private static async IAsyncEnumerable<CatalogItem> ReadRecordsAsync(CatalogItem record)
        {
            await Task.Yield();
            yield return record;
        }

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            var records = catalog.Items.GetAll(cancellationToken);
            var record = await records.SingleAsync(cancellationToken);
            ValueVisibleDuringWrite = encryption.Parse(SecretName, record.Properties[SecretName]);
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            await JsonSerializer.SerializeAsync(target, record.Properties, cancellationToken: cancellationToken);
            return target.Length;
        }
    }
}

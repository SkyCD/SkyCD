using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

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
        using var stream = new MemoryStream();
        await manager.WriteCatalogPartAsync(new FileFormatWriteRequest
        {
            FormatId = "test",
            Target = stream,
            Payload = CreateRows(Secret)
        }, "snapshot password");

        Assert.True(encryption.IsPropertyEncrypted(writer.ValueVisibleDuringWrite));
        Assert.Equal(Secret, await ReadAsync(CreateManager("snapshot password"), stream));
    }

    [Fact]
    public async Task DeclaredPropertyCanBeReadWithTheSamePasswordOnAnotherManager()
    {
        using var stream = new MemoryStream();
        var rows = CreateRows(Secret);
        var writer = CreateManager("catalog password");
        await WriteAsync(writer, stream, rows);

        var serialized = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.DoesNotContain(Secret, serialized);
        Assert.Contains("public title", serialized);
        Assert.Equal(Secret, Assert.IsType<Dictionary<string, object?>>(rows[0]["properties"])[SecretName]);

        var unlocked = await ReadAsync(CreateManager("catalog password"), stream);
        Assert.Equal(Secret, unlocked);
        var locked = await ReadAsync(CreateManager("wrong password"), stream);
        Assert.True(EncryptedPropertyService.Instance.IsPropertyEncrypted(locked));

        using var savedWhileLocked = new MemoryStream();
        await WriteAsync(CreateManager(null), savedWhileLocked, CreateRows(locked));
        Assert.Equal(Secret, await ReadAsync(CreateManager("catalog password"), savedWhileLocked));
    }

    [Fact]
    public async Task SavingAPlaintextSecretWithoutPasswordFailsBeforeWriting()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<CatalogProtectionPasswordRequiredException>(() =>
            WriteAsync(CreateManager(null), stream, CreateRows(Secret)));
        Assert.Equal(0, stream.Length);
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

    private static FileFormatManager CreateManager(string? password) =>
        new([new JsonFileFormat(EncryptedPropertyService.Instance)], secretPropertyProviders: [new PropertyProvider()],
            protectionPassword: () => password);

    private static List<Dictionary<string, object?>> CreateRows(object? value) =>
    [
        new()
        {
            ["properties"] = new Dictionary<string, object?>
            {
                [SecretName] = value,
                ["title"] = "public title"
            }
        }
    ];

    private static Task<FileFormatWriteResult> WriteAsync(FileFormatManager manager, Stream target, object payload) =>
        manager.WriteAsync(new FileFormatWriteRequest { FormatId = "test", Target = target, Payload = payload });

    private static async Task<object?> ReadAsync(FileFormatManager manager, Stream source)
    {
        source.Position = 0;
        var result = await manager.ReadAsync(new FileFormatReadRequest { FormatId = "test", Source = source });
        return result.Payload;
    }

    private sealed class PropertyProvider : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [SecretName];
    }

    private sealed class JsonFileFormat(IEncryptedPropertyService encryption) : IFileFormatPluginCapability
    {
        public object? ValueVisibleDuringWrite { get; private set; }

        public FileFormatDescriptor SupportedFormat { get; } = new("test", "Test", [".json"], [], true, true);

        public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
            CancellationToken cancellationToken = default)
        {
            using var json = await JsonDocument.ParseAsync(request.Source, cancellationToken: cancellationToken);
            var serialized = json.RootElement[0].GetProperty("properties").GetProperty(SecretName).GetString();
            return new FileFormatReadResult { Success = true, Payload = encryption.Parse(SecretName, serialized) };
        }

        public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
            CancellationToken cancellationToken = default)
        {
            var rows = Assert.IsType<List<Dictionary<string, object?>>>(request.Payload);
            var properties = Assert.IsType<Dictionary<string, object?>>(rows[0]["properties"]);
            ValueVisibleDuringWrite = encryption.Parse(SecretName, properties[SecretName]);
            await JsonSerializer.SerializeAsync(request.Target, request.Payload, cancellationToken: cancellationToken);
            return new FileFormatWriteResult { Success = true };
        }
    }
}

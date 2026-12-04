using SkyCD.Presentation.Catalog;
using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyAscdEncodingTests
{
    private const string FormatId = "legacy-ascd";
    private const string Header = "# format: skycd-nf 1.0\n";
    private const string Error = "ASCD contains invalid text for its Unicode encoding.";

    [Fact]
    public async Task MalformedTextUsesTheSelectedUiLanguage()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("lt-LT");
            await using var target = new MemoryStream();
            await WriteCompressedAsync(target, InvalidUtf8("json"));
            target.Position = 0;
            var result = await new LegacyAscdPlugin().ReadAsync(new FileFormatReadRequest
            {
                FormatId = FormatId,
                FileName = "invalid.ascd",
                Source = target
            });
            Assert.False(result.Success);
            Assert.Equal("ASCD faile yra netinkamas Unikodo koduotės tekstas.", result.Error);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
    private const string JsonRow = """{"id":"json","name":"Žąsis 😀"}""";
    private const string XmlRow = """{"id":"xml","name":"XML","properties":"<properties><property name=\"Note\" value=\"Žąsis 😀\" /></properties>"}""";

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf8-bom")]
    [InlineData("utf16-le")]
    [InlineData("utf16-be")]
    [InlineData("utf32-le")]
    [InlineData("utf32-be")]
    public async Task ValidJsonAndXmlRecordsKeepTheirUnicodeAcrossSupportedEncodings(string encodingName)
    {
        using var workspace = new TestWorkspace();
        var output = workspace.GetPath("catalog.ascd");
        var encoding = GetEncoding(encodingName);
        await WriteCompressedAsync(output, [.. encoding.GetPreamble(), .. encoding.GetBytes(Header + JsonRow + "\n" + XmlRow + "\n")]);
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);

        var entries = await new CatalogLoadService(formats).LoadAsync(output,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>());
        Assert.Equal("Žąsis 😀", Assert.Single(entries, entry => entry.Id == "json").Name);
        Assert.Equal("Žąsis 😀", Assert.Single(entries, entry => entry.Id == "xml").Properties["Note"]);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("boundary")]
    [InlineData("truncated")]
    public async Task MalformedUtf8FailsWithoutAReplacementPayload(string scenario)
    {
        await using var target = new MemoryStream();
        await WriteCompressedAsync(target, InvalidUtf8(scenario));
        target.Position = 0;
        var result = await new LegacyAscdPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = FormatId,
            FileName = "invalid.ascd",
            Source = target
        });
        Assert.False(result.Success);
        Assert.Equal(Error, result.Error);
        Assert.Null(result.Payload);
    }

    [Theory]
    [InlineData("utf8-bom")]
    [InlineData("utf16-le")]
    [InlineData("utf16-be")]
    [InlineData("utf32-le")]
    [InlineData("utf32-be")]
    public async Task MalformedTextIsStillRejectedWhenAnEncodingBomIsPresent(string encodingName)
    {
        var encoding = GetEncoding(encodingName);
        byte[] invalid = encodingName switch
        {
            "utf8-bom" => [0xC3, 0x28],
            "utf16-le" => [0x00, 0xD8],
            "utf16-be" => [0xD8, 0x00],
            "utf32-le" => [0x00, 0x00, 0x11, 0x00],
            _ => [0x00, 0x11, 0x00, 0x00]
        };
        await using var target = new MemoryStream();
        await WriteCompressedAsync(target, [.. encoding.GetPreamble(),
            .. encoding.GetBytes(Header + JsonRow + "\n"), .. invalid, .. encoding.GetBytes("\n")]);
        target.Position = 0;
        var result = await new LegacyAscdPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = FormatId,
            FileName = "bad-bom.ascd",
            Source = target
        });
        Assert.False(result.Success);
        Assert.Equal(Error, result.Error);
        Assert.Null(result.Payload);
    }

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf32-le")]
    public async Task ReaderHandlesFragmentedNonSeekableSourceAndLeavesItOpen(string encodingName)
    {
        var encoding = GetEncoding(encodingName);
        await using var target = new MemoryStream();
        await WriteCompressedAsync(target, [.. encoding.GetPreamble(), .. encoding.GetBytes(Header + JsonRow)]);
        await using var source = new FragmentedReadStream(target.ToArray());
        var result = await new LegacyAscdPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = FormatId,
            FileName = "fragmented.ascd",
            Source = source
        });
        Assert.True(result.Success, result.Error);
        var entries = CatalogImportTests.Extract(result.Payload!);
        Assert.Equal("Žąsis 😀", Assert.Single(entries).Name);
        Assert.True(source.CanRead);
    }

    [Fact]
    public async Task MalformedAscdDoesNotReplaceExistingCatalogAfterEarlierValidRecords()
    {
        using var workspace = new TestWorkspace();
        var source = workspace.GetPath("invalid.ascd");
        await WriteCompressedAsync(source, InvalidUtf8("boundary"));
        using var database = new DatabaseManager();
        using var connection = database.Connect("default", workspace.GetPath("existing"));
        var repository = Assert.IsType<CatalogDocumentRepository>(new RepositoryManager(database).For<CatalogDocument>());
        repository.Save("existing", new CatalogDocument { Id = "existing", Name = "Existing catalog entry" });
        var formats = new FileFormatManager([new LegacyAscdPlugin()]);
        var replacementStarted = false;

        var failure = await Assert.ThrowsAsync<FileFormatReadFailedException>(() =>
            new CatalogLoadService(formats).LoadAsync(source, (payload, _) =>
            {
                var entries = CatalogImportTests.Extract(payload!);
                replacementStarted = true;
                foreach (var entry in entries)
                {
                    repository.Save(entry.Id, entry);
                }

                return entries;
            }, new Progress<int>()));
        Assert.Contains(Error, failure.Message);
        Assert.False(replacementStarted);
        Assert.Equal("existing", Assert.Single(repository.GetAll()).Id);
    }

    private static byte[] InvalidUtf8(string scenario)
    {
        const string prefix = Header + JsonRow + "\n";
        if (scenario == "truncated")
        {
            return [.. Encoding.UTF8.GetBytes(prefix), 0xE2, 0x82];
        }

        var record = scenario == "xml" ? XmlRow : """{"id":"bad","name":"Žąsis 😀"}""";
        const string marker = "Žąsis 😀";
        var index = record.IndexOf(marker, StringComparison.Ordinal);
        var start = Encoding.UTF8.GetBytes(prefix + record[..index]);
        var padding = scenario == "boundary"
            ? Enumerable.Repeat((byte)'a', 8192 - start.Length - 1)
            : Enumerable.Empty<byte>();
        var end = Encoding.UTF8.GetBytes(record[(index + marker.Length)..] + "\n");
        return [.. start, .. padding, 0xC3, 0x28, .. end];
    }

    private static Encoding GetEncoding(string name) => name switch
    {
        "utf8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        "utf8-bom" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
        "utf16-le" => Encoding.Unicode,
        "utf16-be" => Encoding.BigEndianUnicode,
        "utf32-le" => Encoding.UTF32,
        "utf32-be" => new UTF32Encoding(bigEndian: true, byteOrderMark: true),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private sealed class FragmentedReadStream(byte[] content) : MemoryStream(content, writable: false)
    {
        public override bool CanSeek => false;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    private static async Task WriteCompressedAsync(string path, byte[] bytes)
    {
        await using var file = File.Create(path);
        await WriteCompressedAsync(file, bytes);
    }

    private static async Task WriteCompressedAsync(Stream target, byte[] bytes)
    {
        await using var compressed = new DeflateStream(target, CompressionLevel.Optimal, leaveOpen: true);
        await compressed.WriteAsync(bytes);
    }
}

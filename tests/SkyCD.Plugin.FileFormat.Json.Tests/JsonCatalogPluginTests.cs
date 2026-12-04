using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class JsonCatalogPluginTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ReadAsync_DistinguishesInvalidUtf8FromLiteralReplacementCharacter(bool withBom, bool validUtf8)
    {
        var name = validUtf8 ? "Invoice Caf\uFFFD.pdf" : "Invoice Café.pdf";
        var json = $$"""
                     {"schemaVersion":"skycd.catalog.v1","payload":[{"nodeId":"1","kind":"file","name":"{{name}}"}]}
                     """;
        var encoding = validUtf8 ? Encoding.UTF8 : Encoding.Latin1;
        var bytes = (withBom ? Encoding.UTF8.GetPreamble() : []).Concat(encoding.GetBytes(json)).ToArray();
        await using var source = new MemoryStream(bytes);

        var result = await new JsonCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            Source = source
        });

        if (validUtf8)
        {
            Assert.True(result.Success, result.Error);
            var payload = Assert.IsType<JsonElement>(result.Payload);
            Assert.Equal(name, payload[0].GetProperty("name").GetString());
        }
        else
        {
            Assert.False(result.Success);
            Assert.Contains("invalid UTF-8", result.Error, StringComparison.Ordinal);
            Assert.Null(result.Payload);
        }
    }

    [Theory]
    [InlineData("""{"schemaVersion":"skycd.catalog.v1","payload":[1],"payload":[2]}""", "payload")]
    [InlineData("""{"schemaVersion":"skycd.catalog.v1","schemaVersion":"skycd.catalog.v1","payload":[]}""", "schemaVersion")]
    public async Task ReadAsync_RejectsDuplicateEnvelopeProperties(string json, string propertyName)
    {
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var result = await new JsonCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            Source = source
        });

        Assert.False(result.Success);
        Assert.Equal($"JSON catalog envelope contains duplicate property '{propertyName}'.", result.Error);
        Assert.Null(result.Payload);
    }

    [Fact]
    public void GetOpenAndSaveFormats_ExposesJsonPluginMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var saveFormats = service.GetSaveFormats();

        Assert.Contains(openFormats, format => format.FormatId == "skycd-json" && format.Extensions.Contains(".skycd"));
        Assert.Contains(saveFormats, format => format.FormatId == "skycd-json" && format.Extensions.Contains(".skycd"));
    }

    [Fact]
    public async Task WriteAndReadAsync_RoundTripsFixturePayload_WithSchemaEnvelope()
    {
        var service = CreateService();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Json", "catalog-v1.json");

        await using var fixtureStream = File.OpenRead(fixturePath);
        var fixtureRead = await service.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            Source = fixtureStream
        });

        Assert.True(fixtureRead.Success);

        await using var writeStream = new MemoryStream();
        var readPayload = Assert.IsType<JsonElement>(fixtureRead.Payload);
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-json",
            Target = writeStream,
            Payload = readPayload
        });

        Assert.True(writeResult.Success);

        var writtenText = Encoding.UTF8.GetString(writeStream.ToArray());
        Assert.Contains("\"schemaVersion\":\"skycd.catalog.v1\"", writtenText);
        using var writtenDocument = JsonDocument.Parse(writtenText);
        var writtenPayload = writtenDocument.RootElement.GetProperty("payload");
        Assert.Equal("Žalias katalogas", writtenPayload.GetProperty("title").GetString());

        writeStream.Position = 0;
        var roundTrip = await service.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            Source = writeStream
        });

        Assert.True(roundTrip.Success);
        var payload = Assert.IsType<JsonElement>(roundTrip.Payload);
        Assert.Equal("Žalias katalogas", payload.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ReadAsync_ReturnsFailure_WhenSchemaVersionMissingOrUnknown()
    {
        var service = CreateService();
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"payload\":{\"title\":\"x\"}}"));

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            service.ReadAsync(new FileFormatReadRequest
            {
                FormatId = "skycd-json",
                Source = stream
            }));

        Assert.Contains("schemaVersion", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new JsonCatalogPlugin()]);
    }
}

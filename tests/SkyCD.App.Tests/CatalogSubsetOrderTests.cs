using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Toml.Export;
using SkyCD.Plugin.FileFormat.XmlCatalog.Export;
using SkyCD.Plugin.FileFormat.Yaml.Export;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSubsetOrderTests
{
    [Theory]
    [InlineData("skycd-xml", ".xml", "2", "10")]
    [InlineData("skycd-toml", ".toml", "10", "2")]
    [InlineData("skycd-yaml", ".yaml", "10", "2")]
    public async Task ExportKeepsCanonicalOrderAndCatalogSplitOmitsExportFormats(
        string formatId, string extension, string firstCanonicalId, string secondCanonicalId)
    {
        using var workspace = new TestWorkspace();
        CatalogDocument[] documents =
        [
            new() { Id = "30", Name = "Folder", Type = CatalogDocumentType.Folder },
            new() { Id = "2", ParentId = "30", Name = "Zulu" },
            new() { Id = "10", ParentId = "30", Name = "Alpha" }
        ];
        IFileFormatPluginCapability plugin = formatId switch
        {
            "skycd-xml" => new XmlCatalogPlugin(),
            "skycd-toml" => new TomlCatalogPlugin(),
            _ => new YamlCatalogPlugin()
        };
        var formats = new FileFormatManager([plugin]);
        Assert.Empty(formats.GetRewritableFormats());

        var catalogName = "catalog" + extension;
        var catalogPath = workspace.GetPath(catalogName);
        await new CatalogSaveService(formats).ExportAsync(catalogPath, formatId, documents, []);
        await using var catalogStream = File.OpenRead(catalogPath);
        Assert.Equal([(firstCanonicalId, "30"), (secondCanonicalId, "30"), ("30", "")],
            await ReadAsync(plugin, formatId, catalogName, catalogStream));
    }

    private static async Task<(string Id, string ParentId)[]> ReadAsync(IFileFormatPluginCapability plugin,
        string formatId, string filename, Stream source)
    {
        var reopened = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = formatId,
            FileName = filename,
            Source = source
        });
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(reopened.Payload);
        return rows.Select(row => ((string)row["nodeId"]!, row["parentId"]?.ToString() ?? string.Empty)).ToArray();
    }
}

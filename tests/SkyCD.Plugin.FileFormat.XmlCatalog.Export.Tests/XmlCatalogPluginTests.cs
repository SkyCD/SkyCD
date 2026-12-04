using System.Collections.Generic;
using System.Xml.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.FileFormat.XmlCatalog.Export;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class XmlCatalogPluginTests
{
    [Fact]
    public void GetExportFormats_ExposesXmlPluginMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var exportFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-xml" && format.Extensions.Contains(".xml"));
        Assert.Contains(exportFormats, format => format.FormatId == "skycd-xml" && format.Extensions.Contains(".xml"));
    }

    [Fact]
    public async Task ReadAsync_RejectsInput()
    {
        var result = await new XmlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-xml",
            Source = Stream.Null
        });

        Assert.False(result.Success);
        Assert.Null(result.Payload);
    }

    [Fact]
    public async Task WriteAsync_PreservesHierarchyAndStableOrdering()
    {
        await using var target = new MemoryStream();
        var write = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-xml",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["NodeId"] = "2", ["ParentId"] = "1", ["Kind"] = "File", ["Name"] = "Rock & Roll" },
                new() { ["NodeId"] = "1", ["Kind"] = "Folder", ["Name"] = "Music" }
            }
        });
        Assert.True(write.Success, write.Error);

        target.Position = 0;
        var root = XDocument.Load(target).Root!;
        Assert.Equal(XName.Get("catalog", "urn:skycd:catalog"), root.Name);
        Assert.Equal("1.0", (string?)root.Attribute("schemaVersion"));
        var rows = root.Elements().ToArray();
        Assert.Equal(new[] { "1", "2" }, rows.Select(row => (string?)row.Attribute("nodeId")));
        Assert.Equal("1", (string?)rows[1].Attribute("parentId"));
        Assert.Equal("Rock & Roll", (string?)rows[1].Attribute("name"));
    }

    private static FileFormatManager CreateService() => new([new XmlCatalogPlugin()]);
}

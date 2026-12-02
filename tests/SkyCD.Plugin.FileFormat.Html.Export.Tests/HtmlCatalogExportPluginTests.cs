using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Html.Export;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class HtmlCatalogExportPluginTests
{
    [Fact]
    public void SaveFormats_IncludeHtml_ButOpenFormatsDoNot()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var saveFormats = service.GetSaveFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-html");
        Assert.Contains(saveFormats, format => format.FormatId == "skycd-html" && format.Extensions.Contains(".html"));
    }

    [Fact]
    public async Task ReadAsync_IsBlocked_ForWriteOnlyHtmlFormat()
    {
        var service = CreateService();
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes("<html></html>"));

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            service.ReadAsync(new FileFormatReadRequest
            {
                FormatId = "skycd-html",
                Source = source
            }));

        Assert.Contains("not readable", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WriteAsync_ExportsNavigationAndHeadings_WithEscapedNamesAndSignificantSpaces()
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = "1",
                ["parentId"] = "",
                ["kind"] = "folder",
                ["name"] = "Root <Catalog>",
                ["sizeBytes"] = "0"
            },
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = "2",
                ["parentId"] = "1",
                ["kind"] = "file",
                ["name"] = "track & one.mp3",
                ["sizeBytes"] = "42"
            },
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = "3",
                ["parentId"] = "1",
                ["kind"] = "file",
                ["name"] = "track &  one.mp3",
                ["sizeBytes"] = "43"
            }
        };

        await using var target = new MemoryStream();
        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-html",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success);
        var html = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("<nav", html);
        Assert.Contains("href=\"#node-1\"", html);
        Assert.Contains("Root &lt;Catalog&gt;", html);
        Assert.Contains("<style>.catalog-name { white-space: pre-wrap; overflow-wrap: anywhere; }</style>", html);
        Assert.Contains("<a class=\"catalog-name\" href=\"#node-2\">track &amp; one.mp3</a>", html);
        Assert.Contains("<a class=\"catalog-name\" href=\"#node-3\">track &amp;  one.mp3</a>", html);
        Assert.Contains("<h2 class=\"catalog-name\">track &amp; one.mp3</h2>", html);
        Assert.Contains("<h2 class=\"catalog-name\">track &amp;  one.mp3</h2>", html);
    }

    [Fact]
    public async Task WriteAsync_LinksEachImportedIdToADistinctSection()
    {
        var payload = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "plain", ["name"] = "Control" },
            new() { ["nodeId"] = "with-space ", ["name"] = "Space target" },
            new() { ["nodeId"] = "with-space%20", ["name"] = "Percent target" },
            new() { ["nodeId"] = "with-tab\tinside", ["name"] = "Tab target" }
        };
        await using var target = new MemoryStream();

        var result = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-html",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success, result.Error);
        var html = Encoding.UTF8.GetString(target.ToArray());
        var expectedNames = new[] { "Control", "Space target", "Percent target", "Tab target" };
        for (var index = 0; index < expectedNames.Length; index++)
        {
            var id = $"node-{index + 1}";
            var name = expectedNames[index];
            Assert.Contains($"<a class=\"catalog-name\" href=\"#{id}\">{name}</a>", html);
            Assert.Contains($"<section id=\"{id}\">{Environment.NewLine}<h2 class=\"catalog-name\">{name}</h2>", html);
        }
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new HtmlCatalogExportPlugin()]);
    }
}

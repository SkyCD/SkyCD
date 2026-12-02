using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Markdown.Export;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class MarkdownCatalogExportPluginTests
{
    [Fact]
    public void SaveFormats_IncludeMarkdown_ButOpenFormatsDoNot()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var saveFormats = service.GetSaveFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-md");
        Assert.Contains(saveFormats, format => format.FormatId == "skycd-md" && format.Extensions.Contains(".md"));
    }

    [Fact]
    public async Task ReadAsync_IsBlocked_ForWriteOnlyMarkdownFormat()
    {
        var service = CreateService();
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes("# export"));

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            service.ReadAsync(new FileFormatReadRequest
            {
                FormatId = "skycd-md",
                Source = source
            }));

        Assert.Contains("not readable", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WriteAsync_ExportsDeterministicHierarchy_WithEscaping()
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = "id_01",
                ["parentId"] = "",
                ["kind"] = "folder",
                ["name"] = "Root_[Catalog]",
                ["sizeBytes"] = "0"
            },
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = "part`number``",
                ["parentId"] = "id_01",
                ["kind"] = "file",
                ["name"] = "~~track~~*(demo)&copy;&#169;&#xA9;.mp3",
                ["sizeBytes"] = "42"
            }
        };

        await using var target = new MemoryStream();
        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-md",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success);
        var markdown = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("# SkyCD Catalog Export", markdown);
        Assert.Contains("- `folder` Root\\_\\[Catalog\\] (`nodeId=id_01`)", markdown);
        Assert.Contains("  - `file` \\~\\~track\\~\\~\\*\\(demo\\)\\&copy;\\&#169;\\&#xA9;.mp3 (``` nodeId=part`number`` ```) (`sizeBytes=42`)",
            markdown);
    }

    [Fact]
    public async Task WriteAsync_EscapesAngleBracketsInNames()
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "folder", ["parentId"] = "", ["kind"] = "folder", ["name"] = "Notes & drafts" },
            new() { ["nodeId"] = "file", ["parentId"] = "folder", ["kind"] = "file", ["name"] = "Notes <draft>.txt" }
        };
        await using var target = new MemoryStream();

        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-md",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success);
        var markdown = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("  - `file` Notes \\<draft\\>.txt (`nodeId=file`)", markdown);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public async Task WriteAsync_KeepsMultilineNameInItsNestedListItem(string lineEnding)
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "archive", ["parentId"] = "", ["kind"] = "media", ["name"] = "Photo archive" },
            new() { ["nodeId"] = "notes", ["parentId"] = "archive", ["kind"] = "file", ["name"] = $"Lab notes{lineEnding}- annotated.txt", ["sizeBytes"] = "4096" }
        };
        await using var target = new MemoryStream();

        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-md",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success);
        var nodeLines = Encoding.UTF8.GetString(target.ToArray())
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Skip(2);
        Assert.Collection(nodeLines,
            line => Assert.StartsWith("- `media` Photo archive", line),
            line => Assert.Equal("  - `file` Lab notes␊- annotated.txt (`nodeId=notes`) (`sizeBytes=4096`)", line));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task WriteAsync_RejectsRootWithoutNodeId(string? nodeId)
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = nodeId, ["parentId"] = "", ["kind"] = "file", ["name"] = "track.mp3" }
        };

        await using var target = new MemoryStream();
        var exception = await Assert.ThrowsAsync<FileFormatWriteFailedException>(() =>
            service.WriteAsync(new FileFormatWriteRequest
            {
                FormatId = "skycd-md",
                Target = target,
                Payload = payload
            }));

        Assert.Contains("node ID", exception.Message);
        Assert.Equal(0, target.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task WriteAsync_RejectsRootRowWithoutNodeId(string? nodeId)
    {
        var service = CreateService();
        var payload = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["nodeId"] = nodeId,
                ["parentId"] = "",
                ["kind"] = "file",
                ["name"] = "sample.txt",
                ["sizeBytes"] = "42"
            }
        };

        await using var target = new MemoryStream();
        var exception = await Assert.ThrowsAsync<FileFormatWriteFailedException>(() => service.WriteAsync(
            new FileFormatWriteRequest
            {
                FormatId = "skycd-md",
                Target = target,
                Payload = payload
            }));

        Assert.Contains("requires a nonblank node ID", exception.Message);
        Assert.Equal(0, target.Length);
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new MarkdownCatalogExportPlugin()]);
    }
}

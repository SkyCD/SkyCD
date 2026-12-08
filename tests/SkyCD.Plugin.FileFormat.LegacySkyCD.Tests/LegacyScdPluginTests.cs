using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using Xunit;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

namespace SkyCD.LegacyFormats.Tests;

public class LegacyScdPluginTests
{
    [Theory]
    [InlineData(false, "# Photos")]
    [InlineData(true, "# Photos")]
    [InlineData(false, "  # Photos")]
    [InlineData(true, "  # Photos")]
    public async Task WriteAsync_RejectsCommentPathsBeforeWriting(bool compressed, string name)
    {
        IFileFormatPluginCapability plugin = compressed ? new LegacyCscdPlugin() : new LegacyScdPlugin();
        await using var target = new MemoryStream();
        var result = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = plugin.SupportedFormat.FormatId,
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["nodeId"] = "1", ["kind"] = "folder", ["name"] = "Photos" },
                new() { ["nodeId"] = "2", ["kind"] = "folder", ["name"] = name }
            }
        });

        Assert.False(result.Success);
        Assert.Contains(name, result.Error);
        Assert.Contains("read as a comment", result.Error);
        Assert.Equal(0, target.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_ReportsPerLineAndCompletionProgress(bool compressed)
    {
        IFileFormatPluginCapability plugin = compressed ? new LegacyCscdPlugin() : new LegacyScdPlugin();
        var progress = new RecordingProgress();
        await using var target = new MemoryStream();
        var result = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = plugin.SupportedFormat.FormatId,
            Target = target,
            Progress = progress,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["nodeId"] = "1", ["kind"] = "folder", ["name"] = "Photos" },
                new() { ["nodeId"] = "2", ["parentId"] = "1", ["kind"] = "file", ["name"] = "a.jpg", ["size"] = 10 },
                new() { ["nodeId"] = "3", ["parentId"] = "1", ["kind"] = "file", ["name"] = "b.jpg", ["size"] = 20 }
            }
        });

        Assert.True(result.Success, result.Error);
        Assert.Equal([33, 66, 100, 100], progress.Values);
    }

    [Fact]
    public void AssessDataLoss_ReportsSizePrecisionForLegacySizeFields()
    {
        IDataLossAwareFileFormatCapability[] plugins =
            [new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()];
        var properties = new Dictionary<string, string?>();
        FileFormatDataLossEntry[] entries =
        [
            new("large", null, "large.dat", "file", 1234567890, null, properties),
            new("exact", null, "exact.dat", "file", 1200, null, properties),
            new("folder", null, "Folder", "folder", 1234567890, null, properties)
        ];

        foreach (var plugin in plugins)
        {
            var format = Assert.IsAssignableFrom<IFileFormatPluginCapability>(plugin);
            var assessment = plugin.AssessDataLoss(new FileFormatDataLossRequest(
                format.SupportedFormat.FormatId, null, entries, [], "en-US"));
            var loss = Assert.Single(assessment.Items, item => item.Name == FileFormatDataLossFields.SizePrecision);
            Assert.Equal(1, loss.AffectedCount);
            Assert.Contains("large.dat: 1234567890 bytes", loss.Sample);
        }
    }

    [Fact]
    public async Task ReadAsync_ParsesOwnedScdFixture()
    {
        var plugin = new LegacyScdPlugin();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", "catalog-sample.scd");

        await using var source = File.OpenRead(fixturePath);
        var result = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = source,
            FileName = "catalog-sample.scd"
        });

        Assert.True(result.Success, result.Error);
        var catalog = Assert.IsType<LegacyScdCatalog>(result.Payload);
        Assert.Equal(5, catalog.Entries.Count);
        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Games\Doom.exe");
        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Pictures" && entry.SizeBytes == null);
    }

    [Fact]
    public async Task ReadAsync_ParsesPathWithSquareBrackets()
    {
        var plugin = new LegacyScdPlugin();

        // Create test content with a path that contains square brackets
        var testContent = @"[1MB] [Disk]\Games\Doom.exe
[512KB] [Disk]\Music\Song [Remix].mp3
[Disk]\Software [2023]
[2GB] [Disk]\Backup\Archive [2022-12-31].zip
";

        // Read the test content
        await using var memoryStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(testContent));
        var readResult = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = memoryStream,
            FileName = "test.scd"
        });

        Assert.True(readResult.Success, readResult.Error);
        var catalog = Assert.IsType<LegacyScdCatalog>(readResult.Payload);
        Assert.Equal(4, catalog.Entries.Count);

        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Games\Doom.exe" && entry.SizeBytes == 1048576);
        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Music\Song [Remix].mp3" && entry.SizeBytes == 524288);
        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Software [2023]" && entry.SizeBytes == null);
        Assert.Contains(catalog.Entries, entry => entry.Path == @"[Disk]\Backup\Archive [2022-12-31].zip" && entry.SizeBytes == 2147483648);
    }

    [Fact]
    public async Task ReadAsync_ParsesLegacyScdSample()
    {
        var plugin = new LegacyScdPlugin();
        var samplePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "gamez.scd");

        if (!File.Exists(samplePath))
        {
            Assert.Fail("Historical SCD fixture is missing.");
        }

        var bytes = await File.ReadAllBytesAsync(samplePath);
        await using var stream = new MemoryStream(bytes);

        var result = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = stream,
            FileName = "gamez.scd"
        });

        Assert.True(result.Success);
        var payload = Assert.IsType<LegacyScdCatalog>(result.Payload);
        Assert.NotEmpty(payload.Entries);
        Assert.Equal(466080, payload.Entries[0].SizeBytes);
        Assert.Equal(@"[Gamez]\Jill of the Jungle episodes 1-3 [Epic Megagames][1992].rar", payload.Entries[0].Path);
    }

    [Fact]
    public async Task WriteAsync_RoundTripsCatalog()
    {
        var plugin = new LegacyScdPlugin();
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk]\Folder\  File.txt", SizeBytes = 1200 });
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk]\Readme.md" });

        await using var writeStream = new MemoryStream();
        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "legacy-scd",
            Target = writeStream,
            Payload = catalog
        });

        Assert.True(write.Success);
        writeStream.Position = 0;

        var read = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = writeStream
        });

        Assert.True(read.Success);
        var parsed = Assert.IsType<LegacyScdCatalog>(read.Payload);
        Assert.Equal(2, parsed.Entries.Count);
        Assert.Equal(1200, parsed.Entries[0].SizeBytes);
        Assert.Equal(@"[Disk]\Folder\  File.txt", parsed.Entries[0].Path);
    }

    [Fact]
    public async Task WriteAsync_RoundTripsDeepChildFirstRows()
    {
        const int depth = 68;
        var rows = Enumerable.Range(0, depth).Reverse().Select(index => new Dictionary<string, object?>
        {
            ["id"] = $"id-{index}",
            ["parentId"] = index == 0 ? null : $"id-{index - 1}",
            ["name"] = $"level-{index}",
            ["kind"] = index == depth - 1 ? "file" : "folder",
            ["size"] = index == depth - 1 ? 10 : null
        }).ToArray();

        var plugin = new LegacyScdPlugin();
        await using var target = new MemoryStream();
        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "legacy-scd",
            Target = target,
            Payload = rows
        });

        Assert.True(write.Success, write.Error);
        target.Position = 0;
        var read = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = target
        });

        Assert.True(read.Success, read.Error);
        var catalog = Assert.IsType<LegacyScdCatalog>(read.Payload);
        var leaf = Assert.Single(catalog.Entries, entry => !entry.IsDirectory);
        Assert.Equal(string.Join('\\', Enumerable.Range(0, depth).Select(index => $"level-{index}")), leaf.Path);
        Assert.Equal(10, leaf.SizeBytes);
    }

    [Fact]
    public async Task ReadThenWriteThenReadAsync_RoundTripsFixtureEntries()
    {
        var plugin = new LegacyScdPlugin();
        var samplePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "gamez.scd");

        if (!File.Exists(samplePath))
        {
            Assert.Fail("Historical SCD fixture is missing.");
        }

        var sourceBytes = await File.ReadAllBytesAsync(samplePath);
        await using var source = new MemoryStream(sourceBytes);

        var firstRead = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = source,
            FileName = "gamez.scd"
        });

        Assert.True(firstRead.Success);
        var parsed = Assert.IsType<LegacyScdCatalog>(firstRead.Payload);
        Assert.NotEmpty(parsed.Entries);

        await using var serialized = new MemoryStream();
        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "legacy-scd",
            Target = serialized,
            Payload = parsed,
            FileName = "gamez.scd"
        });

        Assert.True(write.Success);

        serialized.Position = 0;
        var secondRead = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-scd",
            Source = serialized,
            FileName = "gamez.scd"
        });

        Assert.True(secondRead.Success);
        var reparsed = Assert.IsType<LegacyScdCatalog>(secondRead.Payload);
        Assert.Equal(parsed.Entries.Count, reparsed.Entries.Count);
        for (var i = 0; i < parsed.Entries.Count; i++)
        {
            Assert.Equal(parsed.Entries[i].Path, reparsed.Entries[i].Path);
            Assert.NotNull(parsed.Entries[i].SizeBytes);
            Assert.NotNull(reparsed.Entries[i].SizeBytes);
            // Legacy output truncates the numeric field to ten characters.
            Assert.InRange(Math.Abs(parsed.Entries[i].SizeBytes!.Value - reparsed.Entries[i].SizeBytes!.Value), 0, 1024);
        }
    }

    [Theory]
    [InlineData("455,15625  KB   ", 466080L)]
    [InlineData("1.5 MB", 1572864L)]
    [InlineData("8 Bits", 1L)]
    [InlineData("0 Bits", 0L)]
    [InlineData("1024 Bytes", 1024L)]
    [InlineData("1 TB", 1099511627776L)]
    public async Task ReadAsync_ParsesFinalSegmentIndependentlyOfCulture(string size, long expected)
    {
        var plugin = new LegacyScdPlugin();
        await using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"[Disk]\\Folder [2023]\\[{size}] File [Remix].txt"));
        var result = await plugin.ReadAsync(new FileFormatReadRequest { FormatId = "legacy-scd", Source = source });
        Assert.True(result.Success, result.Error);
        var entry = Assert.Single(Assert.IsType<LegacyScdCatalog>(result.Payload).Entries);
        Assert.Equal(@"[Disk]\Folder [2023]\File [Remix].txt", entry.Path);
        Assert.Equal(expected, entry.SizeBytes);
    }

    [Theory]
    [InlineData(0L, "0          Bits ")]
    [InlineData(1024L, "1024       Bytes")]
    [InlineData(1048576L, "1024       KB   ")]
    [InlineData(1200L, "1.171875   KB   ")]
    public async Task WriteAsync_UsesLegacySegmentLayoutAndPadding(long bytes, string token)
    {
        var plugin = new LegacyScdPlugin();
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk]\Folder\File.txt", SizeBytes = bytes });
        await using var target = new MemoryStream();
        var result = await plugin.WriteAsync(new FileFormatWriteRequest { FormatId = "legacy-scd", Target = target, Payload = catalog });
        Assert.True(result.Success, result.Error);
        Assert.Equal($"[Disk]\\Folder\\[{token}] File.txt" + Environment.NewLine,
            System.Text.Encoding.UTF8.GetString(target.ToArray()).TrimStart('\uFEFF'));
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        public List<int> Values { get; } = [];

        public void Report(int value) => Values.Add(value);
    }
}

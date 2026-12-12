using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;
using static SkyCD.LegacyFormats.Tests.LegacyScdTestFiles;

namespace SkyCD.LegacyFormats.Tests;

public sealed class LegacyScdBinaryTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(1024L)]
    public async Task BinaryRoundTrip_PreservesRootFile(long sizeBytes)
    {
        var catalog = new List<CatalogRecord>();
        catalog.Add(PathRecord("Readme.txt", sizeBytes));
        using var files = new LegacyScdTestFiles();
        var stream = files.Output;

        await new LegacyScdBinaryPlugin().WriteAsync(stream, catalog.ToAsyncEnumerable());

        var read = await ReadRecordsAsync(stream);
        var entry = Assert.Single(read);
        Assert.Equal("Readme.txt", entry.Path);
        Assert.Equal(sizeBytes, entry.Size);
        Assert.Equal(CatalogRecordKind.File, entry.Kind);
    }

    [Fact]
    public async Task BinaryRoundTrip_PreservesSiblingFileNamesThatDifferByLeadingSpace()
    {
        CatalogRecord[] rows =
        [
            new("1", "Archive", CatalogRecordKind.Folder),
            new("2", " Cue Sheet.txt", CatalogRecordKind.File) { ParentId = "1", Size = 128 },
            new("3", "Cue Sheet.txt", CatalogRecordKind.File) { ParentId = "1", Size = 1024 }
        ];
        using var files = new LegacyScdTestFiles();
        var stream = files.Output;

        await new LegacyScdBinaryPlugin().WriteAsync(stream, rows.ToAsyncEnumerable());

        var entries = await ReadRecordsAsync(stream);
        Assert.Equal(3, entries.Count);
        Assert.Contains(entries, entry => entry.Path == @"Archive\ Cue Sheet.txt" && entry.Size == 128 && entry.Kind == CatalogRecordKind.File);
        Assert.Contains(entries, entry => entry.Path == @"Archive\Cue Sheet.txt" && entry.Size == 1024 && entry.Kind == CatalogRecordKind.File);
    }

    [Fact]
    public async Task BinaryRoundTrip_PreservesSizeLikePrefixOnParentFolders()
    {
        var catalog = new List<CatalogRecord>();
        catalog.Add(PathRecord(@"[12 Bytes] Root\[42 Bytes] Archive\notes.txt", 101));
        catalog.Add(PathRecord(@"[12 Bytes] Root\Empty"));
        using var files = new LegacyScdTestFiles();
        var stream = files.Output;

        await new LegacyScdBinaryPlugin().WriteAsync(stream, catalog.ToAsyncEnumerable());

        var entries = await ReadRecordsAsync(stream);
        Assert.Equal(4, entries.Count);
        AssertFolder(Assert.Single(entries, entry => entry.Path == "[12 Bytes] Root"), "[12 Bytes] Root");
        AssertFolder(Assert.Single(entries, entry => entry.Path == @"[12 Bytes] Root\[42 Bytes] Archive"), @"[12 Bytes] Root\[42 Bytes] Archive");
        AssertFolder(Assert.Single(entries, entry => entry.Path == @"[12 Bytes] Root\Empty"), @"[12 Bytes] Root\Empty");
        var file = Assert.Single(entries, entry => entry.Path == @"[12 Bytes] Root\[42 Bytes] Archive\notes.txt");
        Assert.Equal(101L, file.Size);
        Assert.Equal(CatalogRecordKind.File, file.Kind);

        static void AssertFolder(CatalogRecord entry, string path)
        {
            Assert.Equal(path, entry.Path);
            Assert.Equal(CatalogRecordKind.Folder, entry.Kind);
        }
    }

    [Fact]
    public async Task BinaryWriteAsync_UsesHistoricalLayoutAndIndependentDecoder()
    {
        var catalog = new List<CatalogRecord>();
        catalog.Add(PathRecord(@"[Disk]\Folder\Readme.txt", 1536));
        catalog.Add(PathRecord(@"[Disk]\Empty"));
        using var files = new LegacyScdTestFiles();
        var stream = files.Output;

        var result = await new LegacyScdBinaryPlugin().WriteAsync(stream, catalog.ToAsyncEnumerable());

        var bytes = await File.ReadAllBytesAsync(stream);
        Assert.Equal(bytes.LongLength, result);
        Assert.True(bytes.Length > 5519);
        Assert.Equal("# SkyCD File\r\n", System.Text.Encoding.ASCII.GetString(bytes, 0, 14));
        Assert.Equal(4d, BitConverter.ToDouble(bytes, 391));
        var nodes = DecodeHistoricalNodes(bytes);
        Assert.Equal(("", "n0000001", "[Disk]"), nodes[0]);
        Assert.Equal(("n0000001", "n0000002", "Folder"), nodes[1]);
        Assert.Equal(("n0000002", "n0000003", "[1.5        KB   ] Readme.txt"), nodes[2]);
        Assert.Equal(("n0000001", "n0000004", "Empty"), nodes[3]);
    }

    private static List<(string Parent, string Key, string Text)> DecodeHistoricalNodes(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, 5519, bytes.Length - 5519);
        var ansi = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        using var reader = new BinaryReader(stream, ansi);
        var nodes = new List<(string Parent, string Key, string Text)>();
        while (stream.Position < stream.Length)
        {
            nodes.Add((Read(), Read(), Read()));
        }

        return nodes;

        string Read() => ansi.GetString(reader.ReadBytes(reader.ReadUInt16()));
    }
    [Theory]
    [InlineData("binary-sample.scd")]
    [InlineData("text-sample.scd")]
    public async Task ReadAsync_PreservesTreeAndSizes(string name)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", name);
        var entries = await ReadRecordsAsync(source);
        Assert.Equal(4, entries.Count);
        var root = Assert.Single(entries, entry => entry.Path == "[Disk]");
        Assert.Equal(CatalogRecordKind.Media, root.Kind);
        Assert.Null(root.ParentId);
        var folder = Assert.Single(entries, entry => entry.Path == @"[Disk]\Folder [2023]");
        Assert.Equal(CatalogRecordKind.Folder, folder.Kind);
        Assert.Equal(root.Id, folder.ParentId);
        var file = Assert.Single(entries, entry => entry.Path == @"[Disk]\Folder [2023]\Readme.txt");
        Assert.Equal(1536L, file.Size);
        Assert.Equal(CatalogRecordKind.File, file.Kind);
        Assert.Equal(folder.Id, file.ParentId);
        var empty = Assert.Single(entries, entry => entry.Path == @"[Disk]\Empty");
        Assert.Equal(CatalogRecordKind.Folder, empty.Kind);
        Assert.Equal(root.Id, empty.ParentId);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(5518)]
    [InlineData(5520)]
    [InlineData(5540)]
    public async Task ReadAsync_RejectsTruncatedBinary(int length)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", "binary-sample.scd"));
        using var files = new LegacyScdTestFiles();
        var source = files.WriteSource(bytes[..length]);
        var result = await Assert.ThrowsAnyAsync<IOException>(() => ReadRecordsAsync(source));
        Assert.StartsWith("Invalid legacy binary SCD catalog:", result.Message);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1d)]
    [InlineData(1.5d)]
    [InlineData(double.MaxValue)]
    public async Task ReadAsync_RejectsInvalidNodeCount(double count)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", "binary-sample.scd"));
        BitConverter.GetBytes(count).CopyTo(bytes, 391);
        using var files = new LegacyScdTestFiles();
        var source = files.WriteSource(bytes);
        var result = await Assert.ThrowsAnyAsync<IOException>(() => ReadRecordsAsync(source));
        Assert.Contains("invalid node count", result.Message);
    }

    [Fact]
    public async Task ReadAsync_RejectsMissingParent()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", "binary-sample.scd"));
        // The first node has an empty parent; the second refers to "root".
        bytes[5537] = (byte)'x';
        using var files = new LegacyScdTestFiles();
        var source = files.WriteSource(bytes);
        await Assert.ThrowsAnyAsync<IOException>(() => ReadRecordsAsync(source));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("cycle")]
    [InlineData("null")]
    public async Task ReadAsync_RejectsInvalidTrees(string problem)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Scd", "binary-sample.scd"));
        using var stream = new MemoryStream();
        stream.Write(bytes, 0, 5519);
        stream.Position = 391;
        stream.Write(BitConverter.GetBytes(2d));
        stream.Position = 5519;
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.Latin1, leaveOpen: true))
        {
            var rows = problem switch
            {
                "duplicate" => new[] { ("", "root", "[Disk]"), ("root", "root", "Folder") },
                "cycle" => new[] { ("child", "root", "[Disk]"), ("root", "child", "Folder") },
                _ => new[] { ("", "root", "[Disk]"), ("root", "child", "Fol\0der") }
            };
            foreach (var (parent, key, text) in rows)
            {
                foreach (var value in new[] { parent, key, text })
                {
                    var data = System.Text.Encoding.Latin1.GetBytes(value);
                    writer.Write((ushort)data.Length);
                    writer.Write(data);
                }
            }
        }
        using var files = new LegacyScdTestFiles();
        var source = files.WriteSource(stream.ToArray());
        var result = await Assert.ThrowsAnyAsync<IOException>(() => ReadRecordsAsync(source));
        Assert.StartsWith("Invalid legacy binary SCD catalog:", result.Message);
    }
}

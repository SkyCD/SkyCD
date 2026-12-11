using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.SDK.Capabilities.Catalog;
using Xunit;

namespace SkyCD.LegacyFormats.Tests;

internal sealed class LegacyScdTestFiles : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("skycd-scd-tests-");

    public string Output => Path.Combine(directory.FullName, "output.scd");

    public string WriteSource(byte[] bytes)
    {
        var path = Path.Combine(directory.FullName, "input.scd");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static CatalogRecord PathRecord(string path, long? size = null) =>
        new(string.Empty, string.Empty, size is null ? CatalogRecordKind.Folder : CatalogRecordKind.File)
        {
            Path = path,
            Size = size.GetValueOrDefault()
        };

    public static async Task<IReadOnlyList<CatalogRecord>> ReadRecordsAsync(string path)
    {
        var (records, metadata) = new LegacyScdPlugin().ReadAsync(path);
        var result = await records.ToArrayAsync();
        Assert.Empty(metadata);
        return result;
    }

    public void Dispose() => directory.Delete(recursive: true);
}

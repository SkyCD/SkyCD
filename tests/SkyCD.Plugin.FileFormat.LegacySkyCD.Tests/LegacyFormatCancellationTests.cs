using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.TestFixtures;
using Xunit;

namespace SkyCD.LegacyFormats.Tests;

public sealed class LegacyFormatCancellationTests
{
    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-cscd")]
    [InlineData("legacy-ascd")]
    public async Task LegacyFormats_PropagateCancellationFromInsideReadAndWrite(string formatId)
    {
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), LegacyAscdReaderFixture.CreateReader()]);
        CatalogRecord[] records =
        [
            new("file-1", "first.txt", CatalogRecordKind.File) { Size = 10 },
            new("file-2", "second.txt", CatalogRecordKind.File) { Size = 20 }
        ];
        using var files = new LegacyScdTestFiles();
        using var writeCancellation = new CancellationTokenSource();
        var consumed = 0;
        var canceledRecords = records.ToAsyncEnumerable().Select(record =>
        {
            if (++consumed == 2)
            {
                writeCancellation.Cancel();
            }

            return record;
        });
        var writeException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.WriteCatalogFileAsync(formatId, files.Output, canceledRecords,
                cancellationToken: writeCancellation.Token));
        Assert.Equal(writeCancellation.Token, writeException.CancellationToken);
        Assert.Equal(2, consumed);
        Assert.False(File.Exists(files.Output));

        await manager.WriteCatalogFileAsync(formatId, files.Output, records.ToAsyncEnumerable());
        using var readCancellation = new CancellationTokenSource();
        await using var reader = manager.ReadCatalog(files.Output, formatId, readCancellation.Token).Records.GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());

        readCancellation.Cancel();
        var readException = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await reader.MoveNextAsync());
        Assert.Equal(readCancellation.Token, readException.CancellationToken);
    }
}

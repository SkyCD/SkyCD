using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyFormatCancellationTests
{
    [Theory]
    [InlineData("advanced-skycd")]
    public async Task LegacyFormats_PropagateCancellationFromInsideReadAndWrite(string formatId)
    {
        var manager = new FileFormatManager(
        [
            LegacyAscdReaderFixture.CreateReader()
        ]);
        CatalogItem[] records =
        [
            new("file-1", "first.txt", CatalogItemKind.File) { Size = 10 },
            new("file-2", "second.txt", CatalogItemKind.File) { Size = 20 }
        ];
        using var workspace = new TestWorkspace();
        var output = workspace.GetPath("catalog.out");
        using var writeCancellation = new CancellationTokenSource();
        var consumed = 0;
        var canceledRecords = new CatalogItemCollection(records.Select(record =>
        {
            if (++consumed == 2)
            {
                writeCancellation.Cancel();
            }

            return record;
        }));
        var writeException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.WriteCatalogFileAsync(formatId, output, canceledRecords,
                cancellationToken: writeCancellation.Token));
        Assert.Equal(writeCancellation.Token, writeException.CancellationToken);
        Assert.Equal(2, consumed);
        Assert.False(File.Exists(output));

        await manager.WriteCatalogFileAsync(formatId, output, new CatalogItemCollection(records));
        using var readCancellation = new CancellationTokenSource();
        readCancellation.Cancel();
        var readException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.ReadCatalog(output, formatId, readCancellation.Token));
        Assert.Equal(readCancellation.Token, readException.CancellationToken);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;
using SkyCD.TestFixtures;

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
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["id"] = "file-1", ["kind"] = "file", ["name"] = "first.txt", ["size"] = 10 },
            new() { ["id"] = "file-2", ["kind"] = "file", ["name"] = "second.txt", ["size"] = 20 }
        };
        using var writeCancellation = new CancellationTokenSource();
        await using var cancelledTarget = new MemoryStream();
        var writeProgress = new CancelOnProgress(writeCancellation);
        var writeException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.WriteAsync(new FileFormatWriteRequest
            {
                FormatId = formatId,
                Target = cancelledTarget,
                Payload = rows,
                Progress = writeProgress
            }, writeCancellation.Token));
        Assert.Equal(writeCancellation.Token, writeException.CancellationToken);
        Assert.Equal(1, writeProgress.Reports);

        await using var input = new MemoryStream();
        await manager.WriteAsync(new FileFormatWriteRequest { FormatId = formatId, Target = input, Payload = rows });
        input.Position = 0;
        using var readCancellation = new CancellationTokenSource();
        var readProgress = new CancelOnProgress(readCancellation);
        var readException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.ReadAsync(new FileFormatReadRequest
            {
                FormatId = formatId,
                Source = input,
                Progress = readProgress
            }, readCancellation.Token));
        Assert.Equal(readCancellation.Token, readException.CancellationToken);
        Assert.Equal(1, readProgress.Reports);
    }

    private sealed class CancelOnProgress(CancellationTokenSource cancellation) : IProgress<int>
    {
        public int Reports { get; private set; }

        public void Report(int value)
        {
            Reports++;
            cancellation.Cancel();
        }
    }
}

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Host.Media;

internal sealed class FileMetadataGatheringInput(
    Func<CancellationToken, Task<Stream>> openSource, long budget, CancellationToken token) : MetadataGatheringInput
{
    private MetadataReadStream? opened;

    protected override Stream OpenStream()
    {
        token.ThrowIfCancellationRequested();
        var source = openSource(token).GetAwaiter().GetResult();
        return opened = new MetadataReadStream(source, budget, token);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            opened?.Dispose();

        base.Dispose(disposing);
    }
}

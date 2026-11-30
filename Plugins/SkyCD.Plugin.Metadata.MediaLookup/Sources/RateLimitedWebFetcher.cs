using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.OnlineMetadata.Sources;

namespace SkyCD.Plugin.Metadata.MediaLookup.Sources;

internal sealed class RateLimitedWebFetcher(IWebFetcher fetcher) : IWebFetcher
{
    private readonly SemaphoreSlim slot = new(1);
    private long lastRequest;

    public async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        await slot.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (lastRequest != 0)
            {
                var wait = 1000 - (Environment.TickCount64 - lastRequest);
                if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait), cancellationToken).ConfigureAwait(false);
            }
            lastRequest = Environment.TickCount64;
            return await fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.Release();
        }
    }
}

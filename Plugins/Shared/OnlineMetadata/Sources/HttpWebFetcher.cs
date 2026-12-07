using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.OnlineMetadata.Sources;

/// <summary>Fetches metadata through the host transport using the caller's timeout and cancellation.</summary>
internal sealed class HttpWebFetcher(IHttpClient httpClient, TimeSpan minimumRequestInterval = default) : IWebFetcher
{
    private const string UserAgent = "SkyCD/3.0 OnlineMetadata (+https://github.com/SkyCD/SkyCD)";

    private readonly IHttpClient http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        using var response = await http.SendAsync(request, cancellationToken, minimumRequestInterval)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class PluginHttpClient(HttpClient client, TimeProvider clock, Version hostVersion,
    Func<bool> isNetworkAvailable) : IHttpClient
{
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static IHttpClient Create(Version hostVersion, Func<bool> isNetworkAvailable) =>
        new PluginHttpClient(SharedClient, TimeProvider.System, hostVersion, isNetworkAvailable);

    private readonly SemaphoreSlim requestSlot = new(1);
    private readonly Dictionary<string, RequestTiming> origins = new(StringComparer.OrdinalIgnoreCase);

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken, TimeSpan minimumRequestInterval = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumRequestInterval, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is not { IsAbsoluteUri: true } url ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("An absolute HTTP(S) URL is required.", nameof(request));
        }

        EnsureNetworkAvailable(cancellationToken);
        if (request.Headers.UserAgent.Count == 0)
        {
            request.Headers.UserAgent.ParseAdd($"SkyCD/{hostVersion} (+https://github.com/SkyCD/SkyCD)");
        }
        var origin = url.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
        Task<HttpResponseMessage>? pendingResponse = null;
        while (pendingResponse is null)
        {
            TimeSpan remaining = default;
            await requestSlot.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (origins.TryGetValue(origin, out var previous))
                {
                    var interval = minimumRequestInterval > previous.Interval
                        ? minimumRequestInterval
                        : previous.Interval;
                    remaining = interval - clock.GetElapsedTime(previous.Timestamp);
                }

                if (remaining <= TimeSpan.Zero)
                {
                    EnsureNetworkAvailable(cancellationToken);
                    origins[origin] = new RequestTiming(clock.GetTimestamp(), minimumRequestInterval);
                    pendingResponse = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken);
                }
            }
            finally
            {
                requestSlot.Release();
            }

            if (pendingResponse is null)
            {
                var delay = remaining > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : remaining;
                await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
            }
        }

        return await pendingResponse.ConfigureAwait(false);
    }

    private void EnsureNetworkAvailable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!isNetworkAvailable())
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "No network connection is available.");
        }
    }

    private readonly record struct RequestTiming(long Timestamp, TimeSpan Interval);
}

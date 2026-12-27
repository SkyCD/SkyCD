using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Networking;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class SharedHttpClient(HttpClient client, TimeProvider clock, NuGetVersion hostVersion,
    INetworkAvailability networkAvailability) : IHttpClientService
{
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static IHttpClientService Create(NuGetVersion hostVersion, INetworkAvailability networkAvailability) =>
        new SharedHttpClient(SharedClient, TimeProvider.System, hostVersion, networkAvailability);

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

        cancellationToken.ThrowIfCancellationRequested();
        if (request.Headers.UserAgent.Count == 0)
        {
            request.Headers.UserAgent.ParseAdd($"SkyCD/{hostVersion} (+https://github.com/SkyCD/SkyCD)");
        }
        var origin = url.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
        Task<HttpResponseMessage>? pendingResponse = null;
        while (pendingResponse is null)
        {
            await WaitUntilOnlineAsync(cancellationToken).ConfigureAwait(false);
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

                if (remaining <= TimeSpan.Zero && networkAvailability.IsOnline)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    origins[origin] = new RequestTiming(clock.GetTimestamp(), minimumRequestInterval);
                    pendingResponse = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken);
                }
            }
            finally
            {
                requestSlot.Release();
            }

            if (remaining > TimeSpan.Zero)
            {
                var delay = remaining > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : remaining;
                await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
            }
        }

        return await pendingResponse.ConfigureAwait(false);
    }

    private async Task WaitUntilOnlineAsync(CancellationToken cancellationToken)
    {
        if (networkAvailability.IsOnline)
        {
            return;
        }

        var online = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChangedState(object? sender, EventArgs args)
        {
            if (networkAvailability.IsOnline)
            {
                online.TrySetResult();
            }
        }

        networkAvailability.ChangedState += OnChangedState;
        try
        {
            if (!networkAvailability.IsOnline)
            {
                await online.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            networkAvailability.ChangedState -= OnChangedState;
        }
    }

    private readonly record struct RequestTiming(long Timestamp, TimeSpan Interval);
}

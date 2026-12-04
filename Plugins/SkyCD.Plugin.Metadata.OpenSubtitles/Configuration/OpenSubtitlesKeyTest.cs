using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;

internal static class OpenSubtitlesKeyTest
{
    private const string ProbeUrl = "https://api.opensubtitles.com/api/v1/subtitles?query=hello&languages=en";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    internal static Task<string> RunAsync(string? key, CancellationToken cancellationToken) =>
        RunAsync(key, cancellationToken, null);

    internal static async Task<string> RunAsync(string? key, CancellationToken cancellationToken, HttpClient? client)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(key)) return OpenSubtitlesSettingsText.TestMissingKey;

        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeUrl);
        if (!request.Headers.TryAddWithoutValidation("Api-Key", key.Trim()))
            return OpenSubtitlesSettingsText.TestFailed;
        request.Headers.UserAgent.ParseAdd("SkyCD/3.0");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var testToken = timeout.Token;
        try
        {
            using var response = await (client ?? Client)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, testToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return OpenSubtitlesSettingsText.TestSucceeded;

            return response.StatusCode switch
            {
                HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    or HttpStatusCode.UnprocessableEntity => OpenSubtitlesSettingsText.TestRejected,
                HttpStatusCode.TooManyRequests => OpenSubtitlesSettingsText.TestQuota,
                _ => OpenSubtitlesSettingsText.TestFailed
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OpenSubtitlesSettingsText.TestTimeout;
        }
        catch (HttpRequestException exception) when (exception.StatusCode is null)
        {
            return OpenSubtitlesSettingsText.TestNetwork;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Response bodies and request headers can contain credentials.
            return OpenSubtitlesSettingsText.TestFailed;
        }
    }
}

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.InternetSource.WebDav.Sources;

internal sealed class WebDavResponseUriHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    public Uri? ResponseUri { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        ResponseUri = response.RequestMessage?.RequestUri ?? request.RequestUri;
        return response;
    }
}

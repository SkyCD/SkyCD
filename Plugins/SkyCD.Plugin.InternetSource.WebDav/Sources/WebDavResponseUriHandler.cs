using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace SkyCD.Plugin.InternetSource.WebDav.Sources;

internal sealed class WebDavResponseUriHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    private static readonly XNamespace Dav = "DAV:";

    public Uri? ResponseUri { get; set; }

    public IReadOnlySet<string> FailedResourceHrefs { get; private set; } = new HashSet<string>();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        ResponseUri = response.RequestMessage?.RequestUri ?? request.RequestUri;
        try
        {
            FailedResourceHrefs = response.StatusCode == HttpStatusCode.MultiStatus &&
                request.Headers.TryGetValues("Depth", out var depths) && depths.Contains("1")
                ? await ReadFailedResourceHrefsAsync(response.Content, cancellationToken).ConfigureAwait(false)
                : new HashSet<string>();
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task<HashSet<string>> ReadFailedResourceHrefsAsync(HttpContent content,
        CancellationToken cancellationToken)
    {
        // WebDav.Client exposes property statuses but drops each resource's own status.
        // HttpContent buffers these bytes so the library can still parse the response as usual.
        var body = await content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var failed = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var stream = new MemoryStream(body, writable: false);
            var document = XDocument.Load(stream);
            if (document.Root?.Name != Dav + "multistatus")
            {
                return failed;
            }

            foreach (var resource in document.Root.Elements(Dav + "response"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var status = resource.Element(Dav + "status")?.Value
                    .Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
                if (status is { Length: >= 2 } &&
                    status[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(status[1], NumberStyles.None, CultureInfo.InvariantCulture, out var code) &&
                    code is >= 300 and <= 599)
                {
                    foreach (var href in resource.Elements(Dav + "href"))
                    {
                        failed.Add(href.Value.Trim());
                    }
                }
            }
        }
        catch (XmlException)
        {
            // Let the library report malformed multistatus bodies through its normal path.
        }

        return failed;
    }
}

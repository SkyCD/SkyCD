using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SkyCD.Plugin.InternetSource.WebDav.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.Tests;

/// <summary>
/// Integration coverage for the WebDav.Client-based WebDAV transport (#625). Every test drives
/// the real <c>WebDavCatalogConnector</c>. A fake <see cref="HttpMessageHandler"/> covers request
/// and response mapping, and a loopback server covers authentication after redirects.
/// </summary>
[Trait("HostPlugin", "SkyCD.Plugin.InternetSource.WebDav")]
public sealed class WebDavCatalogTransportTests
{
    private const string Username = "catalog-user";
    private const string Password = "s3cret-pass";

    // ------------------------------------------------------------------ helpers

    private static RemoteLocation Location(int port, string path = "/pub/docs") =>
        RemoteLocationParser.Parse($"webdav://127.0.0.1:{port}{path}");

    private static RemoteCredentials Credentials(string? password = Password, bool anonymous = false) =>
        new(Username, password, anonymous);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RedirectReauthenticatesOnlyOnTheConfiguredOrigin(bool sameOrigin)
    {
        await using var server = WebApplication.CreateSlimBuilder().Build();
        server.Urls.Add("http://127.0.0.1:0");
        var receivedAuth = new ConcurrentQueue<string>();
        var expectedAuth = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes($"{Username}:{Password}"));
        server.MapMethods("/alias/", ["PROPFIND"], (HttpContext context) => Results.Redirect(
            sameOrigin ? "/pub/docs/" : $"http://localhost:{context.Request.Host.Port}/pub/docs/",
            preserveMethod: true));
        server.MapMethods("/pub/docs/", ["PROPFIND"], (HttpContext context) =>
        {
            var authorization = context.Request.Headers.Authorization.ToString();
            receivedAuth.Enqueue(authorization);
            if (authorization == expectedAuth)
            {
                return Results.Text(ListingBody, "application/xml", statusCode: StatusCodes.Status207MultiStatus);
            }

            context.Response.Headers.WWWAuthenticate = "Basic realm=\"fixture\"";
            return Results.Unauthorized();
        });
        await server.StartAsync();

        var location = Location(new Uri(server.Urls.Single()).Port, "/alias");
        var connector = new WebDavCatalogConnector();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        if (sameOrigin)
        {
            using var session = connector.Connect(location, Credentials(), timeout.Token);
            Assert.Contains(expectedAuth, receivedAuth);
        }
        else
        {
            Assert.Throws<RemoteAuthenticationException>(() => connector.Connect(location, Credentials(), timeout.Token));
            Assert.Equal([string.Empty], receivedAuth);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyFileToAsync_TransfersOnlyOnRequestAndLeavesDestinationOpen(bool exists)
    {
        byte[] contents = [0x00, 0x7f, 0xff];
        using var handler = new FakeWebDavHandler(request =>
        {
            if (request.Method != HttpMethod.Get)
            {
                return Multistatus("<D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>");
            }

            Assert.Equal("/pub/docs/file%20one.txt", request.RequestUri?.AbsolutePath);
            return exists
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(contents) }
                : Status(HttpStatusCode.NotFound);
        });
        using var session = Connector(handler).Connect(Location(80), Credentials(), CancellationToken.None);
        var fileSession = Assert.IsAssignableFrom<IRemoteCatalogFileSession>(session);
        Assert.DoesNotContain(handler.RequestLines, request => request.StartsWith("GET ", StringComparison.Ordinal));
        using var destination = new MemoryStream();

        if (exists)
        {
            await fileSession.CopyFileToAsync("/pub/docs/file one.txt", destination, CancellationToken.None);
            Assert.Equal(contents, destination.ToArray());
        }
        else
        {
            await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                fileSession.CopyFileToAsync("/pub/docs/file one.txt", destination, CancellationToken.None));
            Assert.Empty(destination.ToArray());
        }

        Assert.True(destination.CanWrite);
        Assert.Single(handler.RequestLines, request => request.StartsWith("GET ", StringComparison.Ordinal));
    }

    private static WebDavCatalogConnector Connector(FakeWebDavHandler handler) =>
        new("webdav", 80, handler);

    private static HttpResponseMessage Multistatus(string body) =>
        new(HttpStatusCode.MultiStatus)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/xml"),
        };

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    private const string SelfResponse = """
        <D:response>
          <D:href>/pub/docs/</D:href>
          <D:propstat>
            <D:prop><D:resourcetype><D:collection/></D:resourcetype></D:prop>
            <D:status>HTTP/1.1 200 OK</D:status>
          </D:propstat>
        </D:response>
        """;

    private const string ListingBody = """
        <?xml version="1.0" encoding="utf-8"?>
        <D:multistatus xmlns:D="DAV:">
        """ + SelfResponse + """
          <D:response>
            <D:href>/pub/docs/file%20one.txt</D:href>
            <D:propstat>
              <D:prop>
                <D:resourcetype/>
                <D:getcontentlength>42</D:getcontentlength>
                <D:getlastmodified>2024-05-06T07:08:09Z</D:getlastmodified>
              </D:prop>
              <D:status>HTTP/1.1 200 OK</D:status>
            </D:propstat>
          </D:response>
          <D:response>
            <D:href>sub/</D:href>
            <D:propstat>
              <D:prop>
                <D:resourcetype><D:collection/></D:resourcetype>
                <D:getlastmodified>2024-05-06T07:08:09Z</D:getlastmodified>
              </D:prop>
              <D:status>HTTP/1.1 200 OK</D:status>
            </D:propstat>
          </D:response>
        </D:multistatus>
        """;

    /// <summary>Answers PROPFIND requests from a script keyed on the request.</summary>
    private sealed class FakeWebDavHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond;

        public FakeWebDavHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, _) => Task.FromResult(respond(request)))
        {
        }

        public FakeWebDavHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
            this.respond = respond;

        public List<string> RequestLines { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestLines.Add($"{request.Method} {request.RequestUri} depth={Depth(request)}");
            return respond(request, cancellationToken);
        }

        public static string? Depth(HttpRequestMessage request) =>
            request.Headers.TryGetValues("Depth", out var values) ? values.FirstOrDefault() : null;
    }

    // ------------------------------------------------------------------ nested listings

    [Fact]
    public void Connect_NestedListings_CarryNamesSizesAndTimestamps()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Multistatus(ListingBody));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var entries = session.ListDirectory("/pub/docs");

        var file = Assert.Single(entries, entry => entry.Name == "file one.txt");
        Assert.False(file.IsDirectory);
        Assert.Equal(42, file.Size);
        Assert.Equal("/pub/docs/file one.txt", file.FullName);
        Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc), file.ModifiedUtc);

        var sub = Assert.Single(entries, entry => entry.Name == "sub");
        Assert.True(sub.IsDirectory);
        Assert.Equal(0, sub.Size);

        // The collection's own record never reaches the catalog and the trailing slash
        // collection semantics are honoured.
        Assert.Equal(2, entries.Count);
        Assert.Contains("depth=0", handler.RequestLines[0], StringComparison.Ordinal);
        Assert.Contains("depth=1", handler.RequestLines[1], StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:2121/pub/docs/", handler.RequestLines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Scan_IncludesFilesWithLiteralBackslashesAndCountsTheirBytes()
    {
        var listing = ListingBody
            .Replace("file%20one.txt", "with%5Cbackslash.txt", StringComparison.Ordinal)
            .Replace("sub/", "nested%5Ccollection/", StringComparison.Ordinal);
        var nestedSelf = SelfResponse.Replace("/pub/docs/", "/pub/docs/nested%5Ccollection/", StringComparison.Ordinal);
        using var handler = new FakeWebDavHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/pub/docs/nested%5Ccollection/")
            {
                // Serve an empty collection here so traversal verifies the exact follow-up URI.
                return Multistatus($"<D:multistatus xmlns:D=\"DAV:\">{nestedSelf}</D:multistatus>");
            }

            return request.RequestUri.AbsolutePath == "/pub/docs/" ? Multistatus(listing) : Status(HttpStatusCode.NotFound);
        });
        var scanner = new RemoteCatalogScanner(Connector(handler));

        var result = scanner.ScanDetailed(new RemoteScanOptions("webdav://127.0.0.1:2121/pub/docs",
            username: null, password: null, anonymous: true, mediaName: null, targetParentId: null,
            includeExtendedInfo: true));

        var file = Assert.Single(result.Documents, entry => entry.Name == @"with\backslash.txt");
        Assert.Equal(42, file.Size);
        Assert.Equal(@"/pub/docs/with\backslash.txt", file.Properties["FullName"]);
        Assert.Equal(42, result.Documents[0].Size);
        Assert.Contains(result.Documents, entry => entry.Name == @"nested\collection");
        Assert.Contains(handler.RequestLines, request => request.Contains("/nested%5Ccollection/", StringComparison.Ordinal));
        Assert.Equal(0, result.Statistics.Failed);
    }

    [Fact]
    public void ListDirectory_SpaceOnlyName_PreservesNamePathAndMetadata()
    {
        using var handler = new FakeWebDavHandler(_ =>
            Multistatus(ListingBody.Replace("file%20one.txt", "%20", StringComparison.Ordinal)));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var entries = session.ListDirectory("/pub/docs");

        var file = Assert.Single(entries, entry => !entry.IsDirectory);
        Assert.Equal(" ", file.Name);
        Assert.Equal("/pub/docs/ ", file.FullName);
        Assert.Equal(42, file.Size);
        Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc), file.ModifiedUtc);
        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public void ListDirectory_SkipsFailedMembersAndKeepsMembersWithSuccessfulProperties()
    {
        var body = """
            <D:multistatus xmlns:D="DAV:">
            """ + SelfResponse + """
              <D:response>
                <D:href>/pub/docs/forbidden.txt</D:href>
                <D:status>HTTP/1.1 403 Forbidden</D:status>
              </D:response>
              <D:response>
                <D:href>gone/</D:href>
                <D:status>HTTP/1.1 404 Not Found</D:status>
              </D:response>
              <D:response>
                <D:href>/pub/docs/visible.txt</D:href>
                <D:propstat>
                  <D:prop><D:getetag/></D:prop>
                  <D:status>HTTP/1.1 403 Forbidden</D:status>
                </D:propstat>
                <D:propstat>
                  <D:prop><D:resourcetype/><D:getcontentlength>42</D:getcontentlength></D:prop>
                  <D:status>HTTP/1.1 200 OK</D:status>
                </D:propstat>
              </D:response>
            </D:multistatus>
            """;
        using var handler = new FakeWebDavHandler(_ => Multistatus(body));
        using var session = Connector(handler).Connect(Location(2121), Credentials(), CancellationToken.None);

        var entry = Assert.Single(session.ListDirectory("/pub/docs"));

        Assert.Equal("visible.txt", entry.Name);
        Assert.Equal(42, entry.Size);
    }

    [Fact]
    public void ListDirectory_RedirectedCollection_UsesTheFinalRequestUri()
    {
        using var handler = new FakeWebDavHandler(request =>
        {
            var response = Multistatus(ListingBody);
            if (request.RequestUri!.AbsolutePath == "/alias/")
            {
                response.RequestMessage = new HttpRequestMessage(
                    request.Method, new Uri(request.RequestUri, "/pub/docs/"));
            }

            return response;
        });
        var connector = Connector(handler);

        using var direct = connector.Connect(Location(2121), Credentials(anonymous: true), CancellationToken.None);
        using var redirected = connector.Connect(Location(2121, "/alias"), Credentials(anonymous: true), CancellationToken.None);

        var entries = redirected.ListDirectory("/alias");

        Assert.Equal(2, entries.Count);
        Assert.Equal(direct.ListDirectory("/pub/docs").ToArray(), entries.ToArray());
        Assert.Equal("/pub/docs/file one.txt", entries.Single(entry => !entry.IsDirectory).FullName);
        Assert.Equal("/pub/docs/sub", entries.Single(entry => entry.IsDirectory).FullName);
    }

    [Fact]
    public void ListDirectory_ChildCollection_UsesTheResolvedRequestUri()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Multistatus(ListingBody));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        session.ListDirectory("/pub/docs/sub");

        Assert.Contains("http://127.0.0.1:2121/pub/docs/sub/", handler.RequestLines[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("percent%2520", "percent%20")]
    [InlineData("percent%252F", "percent%2F")]
    [InlineData("with%20space", "with space")]
    public void ListDirectory_ChildCollection_RoundTripsItsEscapedPath(string escapedName, string name)
    {
        var childPath = $"/pub/docs/{escapedName}/";
        var childResponse = SelfResponse.Replace("/pub/docs/", childPath, StringComparison.Ordinal);
        using var handler = new FakeWebDavHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/pub/docs/" => Multistatus($"<D:multistatus xmlns:D=\"DAV:\">{SelfResponse}{childResponse}</D:multistatus>"),
            var path when path == childPath => Multistatus($"<D:multistatus xmlns:D=\"DAV:\">{childResponse}</D:multistatus>"),
            _ => Status(HttpStatusCode.NotFound)
        });
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var child = Assert.Single(session.ListDirectory("/pub/docs"));

        Assert.True(child.IsDirectory);
        Assert.Equal(name, child.Name);
        Assert.Equal($"/pub/docs/{name}", child.FullName);
        Assert.Empty(session.ListDirectory(child.FullName));
    }

    // ------------------------------------------------------------------ authentication

    [Fact]
    public void Connect_RejectedCredentials_FailsWithTypedAuthenticationError()
    {
        using var handler = new FakeWebDavHandler(_ => Status(HttpStatusCode.Unauthorized));
        var connector = Connector(handler);
        const string wrongPassword = "wrong-secret-9234";

        var exception = Assert.Throws<RemoteAuthenticationException>(() =>
            connector.Connect(Location(2121), Credentials(wrongPassword), CancellationToken.None));

        Assert.Equal(
            LocalizationService.Current.Get(TextKeys.WebDavAuthenticationFailed),
            exception.Message);
        Assert.DoesNotContain(wrongPassword, exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_AnonymousAccess_ConnectsWithoutCredentials()
    {
        using var handler = new FakeWebDavHandler(_ =>
            Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>"));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(anonymous: true), CancellationToken.None);
        Assert.NotNull(session);
    }

    // ------------------------------------------------------------------ typed status mapping

    [Fact]
    public void ListDirectory_MissingCollection_FailsWithTypedDirectoryError()
    {
        // The connect probe is lenient about a missing path; the listing reports it typed.
        using var handler = new FakeWebDavHandler(_ => Status(HttpStatusCode.NotFound));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121, "/missing"), Credentials(), CancellationToken.None);
        var exception = Assert.Throws<RemoteDirectoryNotFoundException>(() => session.ListDirectory("/missing"));
        Assert.Contains("/missing", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ListDirectory_Forbidden_FailsWithTypedListingError()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Status(HttpStatusCode.Forbidden));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var exception = Assert.Throws<RemoteListingNotSupportedException>(() => session.ListDirectory("/pub/docs"));

        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.WebDavListingNotSupported, "/pub/docs"),
            exception.Message);
    }

    [Fact]
    public void ListDirectory_MalformedMultistatus_FailsWithTypedListingError()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Multistatus("<html><body>not a multistatus</body></html>"));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        Assert.Throws<RemoteListingNotSupportedException>(() => session.ListDirectory("/pub/docs"));
    }

    [Fact]
    public void ListDirectory_MissingMultistatusBody_FailsWithTypedListingError()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Multistatus(string.Empty));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        Assert.Throws<RemoteListingNotSupportedException>(() => session.ListDirectory("/pub/docs"));
    }

    [Fact]
    public void ListDirectory_ServerError_FailsWithConnectionError()
    {
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Status(HttpStatusCode.ServiceUnavailable));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var exception = Assert.Throws<RemoteConnectionException>(() => session.ListDirectory("/pub/docs"));

        Assert.StartsWith(
            LocalizationService.Current.Format(TextKeys.WebDavConnectionFailed, "127.0.0.1:2121"),
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains("503", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ partial failures

    [Fact]
    public void ListDirectory_PartialPropertyFailure_MapsTheAvailableFields()
    {
        const string partial = """
            <?xml version="1.0" encoding="utf-8"?>
            <D:multistatus xmlns:D="DAV:">
            """ + SelfResponse + """
              <D:response>
                <D:href>/pub/docs/broken.bin</D:href>
                <D:propstat>
                  <D:prop><D:resourcetype/></D:prop>
                  <D:status>HTTP/1.1 200 OK</D:status>
                </D:propstat>
                <D:propstat>
                  <D:prop><D:getcontentlength/><D:getlastmodified/></D:prop>
                  <D:status>HTTP/1.1 404 Not Found</D:status>
                </D:propstat>
              </D:response>
            </D:multistatus>
            """;
        using var handler = new FakeWebDavHandler(request =>
            FakeWebDavHandler.Depth(request) == "0"
                ? Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>")
                : Multistatus(partial));
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), CancellationToken.None);
        var entry = Assert.Single(session.ListDirectory("/pub/docs"), item => item.Name == "broken.bin");

        Assert.False(entry.IsDirectory);
        Assert.Equal(0, entry.Size);
        Assert.Null(entry.ModifiedUtc);
    }

    // ------------------------------------------------------------------ cancellation

    [Fact]
    public void Connect_CancelledToken_ThrowsOperationCanceled()
    {
        using var handler = new FakeWebDavHandler(_ =>
            Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>"));
        var connector = Connector(handler);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            connector.Connect(Location(2121), Credentials(), cancelled.Token));
    }

    [Fact]
    public async Task ListDirectory_CancelledDuringRequest_ThrowsOperationCanceled()
    {
        using var cancelled = new CancellationTokenSource();
        using var handler = new FakeWebDavHandler(async (request, token) =>
        {
            if (FakeWebDavHandler.Depth(request) == "0")
            {
                return Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>");
            }

            cancelled.Cancel();
            await Task.Delay(Timeout.Infinite, token);
            return Multistatus(ListingBody);
        });
        var connector = Connector(handler);

        using var session = connector.Connect(Location(2121), Credentials(), cancelled.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Task.Run(() => session.ListDirectory("/pub/docs"), CancellationToken.None));
    }

    // ------------------------------------------------------------------ webdavs

    [Fact]
    public void Connect_WebDavS_RequestsHttps()
    {
        using var handler = new FakeWebDavHandler(_ =>
            Multistatus("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">" + SelfResponse + "</D:multistatus>"));
        var connector = new WebDavCatalogConnector("webdavs", 443, handler);

        using var session = connector.Connect(
            RemoteLocationParser.Parse("webdavs://127.0.0.1/pub/docs"), Credentials(), CancellationToken.None);
        Assert.NotNull(session);
        Assert.Contains("https://127.0.0.1/pub/docs/", handler.RequestLines[0], StringComparison.Ordinal);
    }
}

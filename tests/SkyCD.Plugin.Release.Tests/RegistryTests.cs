using System.Net;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class RegistryTests
{
    private static ReleaseOptions Options => new(new Dictionary<string, string> { ["GH_TOKEN"] = "secret", ["GITHUB_ACTOR"] = "actor" }, Path.GetTempPath());
    private static HttpResponseMessage Index() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("{\"resources\":[{\"@type\":\"PackageBaseAddress/3.0.0\",\"@id\":\"https://nuget.pkg.github.com/SkyCD/download\"}]}"),
    };

    [Theory]
    [InlineData(404)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task OnlyPackage404MeansAbsent(int status)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(_ => ++calls == 1 ? Index() : new((HttpStatusCode)status)));
        var registry = new NuGetRegistryClient(Options, http);
        if (status == 404)
            Assert.Null(await registry.GetPackageDigestAsync("Example.Plugin", "1.2.3"));
        else
            await Assert.ThrowsAsync<HttpRequestException>(() => registry.GetPackageDigestAsync("Example.Plugin", "1.2.3"));
    }

    [Fact]
    public async Task RedirectStripsCredentialsAndHashesActualBytes()
    {
        var payload = Encoding.UTF8.GetBytes("actual-package-bytes");
        var calls = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            calls++;
            if (calls == 1)
                return Index();
            if (calls == 2)
            {
                Assert.NotNull(request.Headers.Authorization);
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://storage.example.invalid/package");
                return redirect;
            }
            Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(payload)), await new NuGetRegistryClient(Options, http).GetPackageDigestAsync("Example.Plugin", "1.2.3"));
    }

    [Fact]
    public async Task InsecureRedirectFails()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            if (++calls == 1)
                return Index();
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://storage.example.invalid/package");
            return redirect;
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new NuGetRegistryClient(Options, http).GetPackageDigestAsync("Example.Plugin", "1.2.3"));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}

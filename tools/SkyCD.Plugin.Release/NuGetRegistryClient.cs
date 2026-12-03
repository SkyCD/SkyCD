using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SkyCD.Plugin.Release;

public sealed class NuGetRegistryClient(ReleaseOptions options, HttpClient http) : INuGetRegistryClient
{
    private async Task<HttpResponseMessage> RequestAsync(Uri uri)
    {
        if (uri.Scheme != "https" || uri.Host != "nuget.pkg.github.com" || !uri.AbsolutePath.StartsWith("/SkyCD/", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected NuGet package endpoint.");
        var authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.Get("GITHUB_ACTOR")}:{options.Get("GH_TOKEN")}")));
        for (var redirects = 0; redirects < 10; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = authorization;
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                return response;
            var location = response.Headers.Location ?? throw new InvalidDataException("Missing registry redirect location.");
            var next = new Uri(uri, location);
            response.Dispose();
            if (next.Scheme != "https")
                throw new InvalidDataException("Registry downloads must remain on HTTPS.");
            // Signed object-storage redirects are public; never forward registry credentials to them.
            if (next.Authority != uri.Authority)
                authorization = null;
            uri = next;
        }
        throw new InvalidDataException("Too many registry redirects.");
    }

    public async Task<string?> GetPackageDigestAsync(string packageId, string version)
    {
        using var indexResponse = await RequestAsync(new Uri("https://nuget.pkg.github.com/SkyCD/index.json"));
        indexResponse.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await indexResponse.Content.ReadAsStreamAsync());
        var addresses = document.RootElement.GetProperty("resources").EnumerateArray()
            .Where(resource => resource.GetProperty("@type").GetString() == "PackageBaseAddress/3.0.0")
            .Select(resource => resource.GetProperty("@id").GetString()!).ToArray();
        if (addresses.Length != 1)
            throw new InvalidDataException("The NuGet service does not provide one package download endpoint.");
        var id = packageId.ToLowerInvariant();
        var normalizedVersion = version.ToLowerInvariant();
        using var response = await RequestAsync(new Uri($"{addresses[0].TrimEnd('/')}/{id}/{normalizedVersion}/{id}.{normalizedVersion}.nupkg"));
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[81920];
        long length = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            length += read;
            if (length > 320 * ReleaseOptions.MiB)
                throw new InvalidDataException("The existing registry package exceeds the download limit.");
            hash.AppendData(buffer.AsSpan(0, read));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

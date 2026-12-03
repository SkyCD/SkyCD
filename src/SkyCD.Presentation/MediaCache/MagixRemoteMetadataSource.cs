using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;

namespace SkyCD.Presentation.MediaCache;

internal sealed class MagixRemoteMetadataSource(string path, string directory, string contentType) : IDisposable
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    public string Path { get; } = path;
    public string ContentType { get; } = contentType;

    public static bool CanRead(CatalogDocument entry) => GetUri(entry) is not null;

    private static Uri? GetUri(CatalogDocument entry)
    {
        var extension = System.IO.Path.GetExtension(entry.Name);
        if (entry.Type != CatalogDocumentType.File ||
            !Equals(entry.Properties.GetValueOrDefault("AccountProvider"), "magix") ||
            string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase) ||
            FileMimeTypeResolver.FromExtension(extension) is null ||
            !Uri.TryCreate(entry.Properties.GetValueOrDefault("URL")?.ToString(), UriKind.Absolute, out var address) ||
            address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort ||
            !address.Host.EndsWith(".magix.com", StringComparison.OrdinalIgnoreCase) ||
            address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0 ||
            !string.Equals(extension, System.IO.Path.GetExtension(address.AbsolutePath), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return address;
    }

    public static async Task<MagixRemoteMetadataSource?> DownloadAsync(CatalogDocument entry,
        CancellationToken cancellationToken, Action? downloading = null, HttpClient? client = null)
    {
        if (GetUri(entry) is not { } address)
        {
            return null;
        }

        client ??= Client;
        using var head = new HttpRequestMessage(HttpMethod.Head, address);
        using var headers = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var mime = headers.Content.Headers.ContentType?.MediaType;
        var expected = FileMimeTypeResolver.FromExtension(System.IO.Path.GetExtension(entry.Name));
        if (!headers.IsSuccessStatusCode || mime is null || !mime.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
            WellKnownAiScanExclusions.ExecutableMimeTypes.Contains(mime, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        downloading?.Invoke();
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, mime, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var directory = Directory.CreateTempSubdirectory("skycd-magix-").FullName;
        var fileName = System.IO.Path.GetFileName(entry.Name);
        var path = System.IO.Path.Combine(directory, fileName);
        var download = new MagixRemoteMetadataSource(path, directory, mime);
        var completed = false;
        try
        {
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            completed = true;
            return download;
        }
        finally
        {
            if (!completed)
            {
                download.Dispose();
            }
        }
    }

    public void Dispose()
    {
        try
        {
            File.Delete(Path);
            Directory.Delete(directory);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

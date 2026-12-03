using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AngleSharp.Html.Parser;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixHttpRefresh
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    internal static readonly Uri ProductsUri = new(MagixServiceCenter.Portal + "myproducts");

    private sealed record SessionCookie(string Name, string Value, string Domain, string Path, double Expires,
        bool Secure, bool HttpOnly);

    private sealed record CookieState(SessionCookie[] Cookies);

    private static string SaveCookies(IEnumerable<SessionCookie> cookies) =>
        JsonSerializer.Serialize(new CookieState(cookies.Where(IsMagixCookie).ToArray()), JsonOptions);

    public static string SaveCookies(IEnumerable<Cookie> cookies) =>
        SaveCookies(cookies.Select(cookie => new SessionCookie(cookie.Name, cookie.Value, cookie.Domain, cookie.Path,
            cookie.Expires == DateTime.MinValue ? -1 : new DateTimeOffset(cookie.Expires.ToUniversalTime()).ToUnixTimeSeconds(),
            cookie.Secure, cookie.HttpOnly)));

    private static CookieContainer RestoreCookies(string state)
    {
        var cookies = new CookieContainer();
        foreach (var saved in JsonSerializer.Deserialize<CookieState>(state, JsonOptions)?.Cookies ?? [])
        {
            if (!IsMagixCookie(saved))
            {
                continue;
            }

            var cookie = new Cookie(saved.Name, saved.Value, saved.Path)
            {
                Secure = saved.Secure,
                HttpOnly = saved.HttpOnly
            };
            if (saved.Expires >= 0)
            {
                cookie.Expires = DateTimeOffset.FromUnixTimeSeconds((long)saved.Expires).UtcDateTime;
            }

            try
            {
                cookies.Add(ProductsUri, cookie);
            }
            catch (CookieException)
            {
                throw new MagixServiceCenterException();
            }
        }

        return cookies;
    }

    private static HttpClient CreateClient(CookieContainer cookies) =>
        new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CookieContainer = cookies,
            AutomaticDecompression = DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };

    public static async Task<(string[]? Names, string? State)> ReadAsync(string state, CancellationToken cancellationToken)
    {
        var cookies = RestoreCookies(state);
        if (cookies.GetCookies(ProductsUri).Count == 0)
        {
            return (null, null);
        }

        using var client = CreateClient(cookies);
        try
        {
            using var response = await client.GetAsync(ProductsUri, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized || IsSignInRedirect(response))
            {
                return (null, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new MagixServiceCenterException();
            }

            using var html = await response.Content.ReadAsStreamAsync(cancellationToken);
            var names = await ReadProductNamesAsync(html, cancellationToken);
            if (names is null)
            {
                return (null, null);
            }

            return (names, SaveCookies(cookies.GetCookies(ProductsUri)));
        }
        catch (HttpRequestException)
        {
            throw new MagixServiceCenterException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MagixServiceCenterException();
        }
    }

    public static async Task<string> ReadFingerprintAsync(string state, CancellationToken cancellationToken)
    {
        using var client = CreateClient(RestoreCookies(state));
        using var response = await client.GetAsync(new Uri(MagixServiceCenter.Portal + "userdata"), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new MagixServiceCenterException();
        }

        using var html = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await new HtmlParser().ParseDocumentAsync(html, cancellationToken);
        var address = document.QuerySelectorAll("td.responsiveCell > b")
            .FirstOrDefault(label => label.TextContent.Trim() == "Email address:")?
            .ParentElement?.NextElementSibling?.TextContent.Trim();
        if (!MailAddress.TryCreate(address, out var account))
        {
            throw new MagixServiceCenterException();
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.Address.ToUpperInvariant())));
    }

    internal static async Task<string[]?> ReadProductNamesAsync(Stream html, CancellationToken cancellationToken)
    {
        using var document = await new HtmlParser().ParseDocumentAsync(html, cancellationToken);
        if (document.QuerySelector("input[type=password]") is not null)
        {
            return null;
        }

        var frame = document.QuerySelector("table.FrameTable");
        var names = frame?.QuerySelectorAll("table.myProductsDetailTable")
            .Select(table => table.QuerySelector("tr:first-child > td.tableColumnTypeHeadline > b")?.TextContent.Trim() ?? "")
            .ToArray();
        if (names is null || names.Any(string.IsNullOrWhiteSpace) ||
            (names.Length == 0 && !frame!.QuerySelectorAll("div").Any(element =>
                element.Children.Length == 0 && element.TextContent.Trim() == "My products")))
        {
            throw new MagixServiceCenterException();
        }

        return names;
    }

    private static bool IsMagixCookie(SessionCookie cookie) =>
        cookie.Domain.TrimStart('.').Equals("magix.com", StringComparison.OrdinalIgnoreCase) ||
        cookie.Domain.TrimStart('.').Equals(ProductsUri.Host, StringComparison.OrdinalIgnoreCase);

    private static bool IsSignInRedirect(HttpResponseMessage response) =>
        (int)response.StatusCode is >= 300 and < 400 &&
        response.Headers.Location is { } location &&
        Uri.TryCreate(ProductsUri, location, out var address) &&
        address.Scheme == Uri.UriSchemeHttps && address.Host == ProductsUri.Host &&
        address.AbsolutePath == ProductsUri.AbsolutePath &&
        address.Query.Split('?', '&').Contains("module=quickregister", StringComparer.Ordinal);
}

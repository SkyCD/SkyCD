using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Playwright;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixServiceCenter
{
    internal const string Portal = "https://ap.magix.com/servicecenter/index.php?lang=US&style=embed14&module=";
    private const string ProductsLink = "a[href*='module=myproducts']";

    public static async Task<(string State, string AccountFingerprint)> ConnectAsync(CancellationToken cancellationToken)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = OperatingSystem.IsWindows() ? "msedge" : "chrome",
            ChromiumSandbox = true,
            Headless = false
        });
        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        using var cancellation = cancellationToken.Register(() => _ = CloseAsync(browser));
        try
        {
            await page.GotoAsync(Portal + "quickregister", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator(ProductsLink).First.WaitForAsync(new() { Timeout = 300_000 });
            var fingerprint = await ReadAccountFingerprintAsync(page);
            var cookies = await context.CookiesAsync([MagixHttpRefresh.ProductsUri.AbsoluteUri]);
            return (MagixHttpRefresh.SaveCookies(cookies.Select(cookie => new MagixHttpRefresh.SessionCookie(
                cookie.Name, cookie.Value, cookie.Domain, cookie.Path, cookie.Expires, cookie.Secure, cookie.HttpOnly))),
                fingerprint);
        }
        catch (PlaywrightException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static async Task<string> ReadAccountFingerprintAsync(IPage page)
    {
        var response = await page.GotoAsync(Portal + "userdata", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (response is not { Ok: true } || !string.Equals(page.Url, Portal + "userdata", StringComparison.Ordinal))
        {
            throw new MagixServiceCenterException();
        }

        var address = await page.Locator("""td.responsiveCell:has(> b:text-is("Email address:")) + td.responsiveCell""")
            .InnerTextAsync();
        if (!MailAddress.TryCreate(address.Trim(), out var account))
        {
            throw new MagixServiceCenterException();
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.Address.ToUpperInvariant())));
    }

    private static async Task CloseAsync(IBrowser browser)
    {
        try
        {
            await browser.CloseAsync();
        }
        catch (PlaywrightException)
        {
            // The browser may already have closed.
        }
    }
}

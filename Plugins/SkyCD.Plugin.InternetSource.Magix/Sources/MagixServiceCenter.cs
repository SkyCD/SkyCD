using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Playwright;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixServiceCenter
{
    private const string Portal = "https://ap.magix.com/servicecenter/index.php?lang=US&style=embed14&module=";
    private const string ProductsLink = "a[href*='module=myproducts']";

    public static async Task<(string[]? Names, string? State, string? AccountFingerprint)> ReadAsync(
        string? state, bool interactive, CancellationToken cancellationToken)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = OperatingSystem.IsWindows() ? "msedge" : "chrome",
            ChromiumSandbox = true,
            Headless = !interactive
        });
        await using var context = await browser.NewContextAsync(new() { StorageState = state });
        var page = await context.NewPageAsync();
        using var cancellation = cancellationToken.Register(() => _ = CloseAsync(browser));
        try
        {
            string? fingerprint = null;
            if (interactive)
            {
                await page.GotoAsync(Portal + "quickregister", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator(ProductsLink).First.WaitForAsync(new() { Timeout = 300_000 });
                fingerprint = await ReadAccountFingerprintAsync(page);
            }

            var response = await page.GotoAsync(Portal + "myproducts",
                new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            if (response is not { Ok: true } ||
                !Uri.TryCreate(page.Url, UriKind.Absolute, out var address) ||
                address.Scheme != "https" || address.Host != "ap.magix.com")
            {
                throw new MagixServiceCenterException();
            }

            if (await page.Locator("input[type=password]").CountAsync() > 0)
            {
                return (null, null, null);
            }

            var tables = page.Locator("table.myProductsDetailTable");
            var names = await tables.EvaluateAllAsync<string[]>(
                """
                tables => tables.map(table =>
                    table.querySelector('tr:first-child > td.tableColumnTypeHeadline > b')?.textContent.trim() ?? '')
                """);
            if (!string.Equals(address.AbsolutePath, "/servicecenter/index.php", StringComparison.Ordinal) ||
                !address.Query.Split('?', '&').Contains("module=myproducts", StringComparer.Ordinal) ||
                names.Any(string.IsNullOrWhiteSpace) ||
                (names.Length == 0 && !await page.Locator("table.FrameTable")
                    .GetByText("My products", new() { Exact = true }).First.IsVisibleAsync()))
            {
                throw new MagixServiceCenterException();
            }

            return (names, await context.StorageStateAsync(), fingerprint);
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

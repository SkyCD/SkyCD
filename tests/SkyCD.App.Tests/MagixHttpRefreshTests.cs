using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MagixHttpRefreshTests
{
    [Fact]
    public async Task RawHtmlImportsNamesWithoutSerialNumbers()
    {
        var names = await ReadAsync("""
            <table class="FrameTable"><tr><td>
                <table class="myProductsDetailTable">
                    <tr><td class="tableColumnTypeHeadline"><b>Movie &amp; Audio</b></td></tr>
                    <tr><td>Serial number</td><td>secret</td></tr>
                </table>
            </td></tr></table>
            """);

        Assert.Equal(["Movie & Audio"], names);
    }

    [Fact]
    public async Task DistinguishesEmptyLibraryFromSignIn()
    {
        Assert.Empty((await ReadAsync("<table class='FrameTable'><tr><td><div>My products</div></td></tr></table>"))!);
        Assert.Null(await ReadAsync("<form><input type='password'></form>"));
        await Assert.ThrowsAsync<MagixServiceCenterException>(() => ReadAsync("<p>Service unavailable</p>"));
    }

    [Fact]
    public async Task UnrelatedCookiesCannotBeReused()
    {
        var stored = MagixHttpRefresh.SaveCookies(
            [new Cookie("session", "secret", "/", "unrelated.invalid")]);

        var result = await MagixHttpRefresh.ReadAsync(stored, CancellationToken.None);

        Assert.Null(result.Names);
        Assert.Null(result.State);
    }

    private static async Task<string[]?> ReadAsync(string html)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
        return await MagixHttpRefresh.ReadProductNamesAsync(stream, CancellationToken.None);
    }
}

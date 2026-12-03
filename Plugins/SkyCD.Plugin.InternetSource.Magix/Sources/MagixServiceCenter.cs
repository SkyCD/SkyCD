using System.Net;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixServiceCenter
{
    internal const string BrowserPluginId = "SkyCD.Plugin.WebBrowser";
    internal const string Portal = "https://ap.magix.com/servicecenter/index.php?lang=US&style=embed14&module=";

    internal delegate Task<IReadOnlyList<Cookie>?> OpenSignIn(Uri url,
        Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>> validate, CancellationToken cancellationToken);

    public static async Task<ConnectedAccount?> ConnectAsync(
        CancellationToken cancellationToken)
    {
        var browserPlugin = ServiceProvider.Resolve<PluginManager>().Plugins
            .FirstOrDefault(plugin => string.Equals(plugin.Id, BrowserPluginId, StringComparison.OrdinalIgnoreCase));
        var browserAssembly = browserPlugin?.Capabilities.FirstOrDefault()?.GetType().Assembly;
        var openSignIn = FindBrowserApi(browserAssembly) ?? throw new MagixBrowserPluginException();
        return await ConnectAsync(openSignIn, cancellationToken);
    }

    internal static async Task<ConnectedAccount?> ConnectAsync(
        OpenSignIn openSignIn, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        ConnectedAccount? result = null;
        var cookies = await openSignIn(new Uri(Portal + "quickregister"), async (captured, cancel) =>
        {
            var (names, state, products) = await MagixHttpRefresh.ReadAsync(MagixHttpRefresh.SaveCookies(captured), cancel);
            if (names is null || state is null || products is null)
            {
                return false;
            }

            var (fingerprint, email) = await MagixHttpRefresh.ReadIdentityAsync(state, cancel);
            result = new ConnectedAccount(names, state, fingerprint, email, products);
            return true;
        }, timeout.Token);

        return cookies is null ? null : result;
    }

    internal sealed record ConnectedAccount(string[] Names, string State, string Fingerprint, string Email,
        MagixProductDetails[] Products);

    internal static OpenSignIn? FindBrowserApi(System.Reflection.Assembly? assembly) =>
        assembly?.GetType("SkyCD.Plugin.Feature.WebBrowser.WebBrowserCookieSession")?
            .GetMethod("SignInAsync", [typeof(Uri), typeof(Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>>),
                typeof(CancellationToken)]) is { IsStatic: true } method &&
        method.ReturnType == typeof(Task<IReadOnlyList<Cookie>>)
            ? method.CreateDelegate<OpenSignIn>()
            : null;
}

using System.Net;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixServiceCenter
{
    internal const string BrowserPluginId = "SkyCD.Plugin.WebBrowser";
    internal const string Portal = "https://ap.magix.com/servicecenter/index.php?lang=US&style=embed14&module=";

    internal delegate Task<IReadOnlyList<Cookie>?> OpenSignIn(Uri url,
        Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>> validate, CancellationToken cancellationToken);

    public static async Task<(string[] Names, string State, string Fingerprint)?> ConnectAsync(
        CancellationToken cancellationToken)
    {
        var browserPlugin = ServiceProvider.Resolve<PluginManager>().Plugins
            .FirstOrDefault(plugin => string.Equals(plugin.Id, BrowserPluginId, StringComparison.OrdinalIgnoreCase));
        var browserAssembly = browserPlugin?.Capabilities.FirstOrDefault()?.GetType().Assembly;
        var openSignIn = FindBrowserApi(browserAssembly) ?? throw new MagixBrowserPluginException();
        return await ConnectAsync(openSignIn, cancellationToken);
    }

    internal static async Task<(string[] Names, string State, string Fingerprint)?> ConnectAsync(
        OpenSignIn openSignIn, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        (string[] Names, string State, string Fingerprint)? result = null;
        var cookies = await openSignIn(new Uri(Portal + "quickregister"), async (captured, cancel) =>
        {
            var (names, state) = await MagixHttpRefresh.ReadAsync(MagixHttpRefresh.SaveCookies(captured), cancel);
            if (names is null || state is null)
            {
                return false;
            }

            var fingerprint = await MagixHttpRefresh.ReadFingerprintAsync(state, cancel);
            result = (names, state, fingerprint);
            return true;
        }, timeout.Token);

        return cookies is null ? null : result;
    }

    internal static OpenSignIn? FindBrowserApi(System.Reflection.Assembly? assembly) =>
        assembly?.GetType("SkyCD.Plugin.Feature.WebBrowser.WebBrowserCookieSession")?
            .GetMethod("SignInAsync", [typeof(Uri), typeof(Func<IReadOnlyList<Cookie>, CancellationToken, Task<bool>>),
                typeof(CancellationToken)]) is { IsStatic: true } method &&
        method.ReturnType == typeof(Task<IReadOnlyList<Cookie>>)
            ? method.CreateDelegate<OpenSignIn>()
            : null;
}

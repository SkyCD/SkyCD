using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.UI.Localization;

namespace SkyCD.App.InternetSources;

/// <summary>Routes SDK remote-catalog messages through the application translations.</summary>
internal sealed class LocalizationRemoteCatalogMessageProvider : IRemoteCatalogMessageProvider
{
    public string Get(string key) => LocalizationService.Current.Get(key);

    public string Format(string key, params object?[] arguments) =>
        LocalizationService.Current.Format(key, arguments!);
}

using System.Globalization;
using SkyCD.UI.Localization;

namespace SkyCD.Cli;

internal static class CliText
{
    internal static string Get(string key) => LocalizationService.Current.Get("core." + key);

    internal static string Format(string key, params object[] arguments) =>
        LocalizationService.Current.Format("core." + key, arguments);

    internal static string? ResolveHelp(string? text, CultureInfo? culture = null) =>
        string.IsNullOrWhiteSpace(text) ? text : LocalizationService.Current.Get(text, culture);
}

using System.Globalization;

namespace SkyCD.UI.Localization;

/// <summary>Short-key lookups within one translation namespace (i18next domain).</summary>
public interface ILocalizationScope
{
    /// <summary>Resolves a short key (for example <c>ui.Title</c>) in the scope namespace.</summary>
    string Get(string key, CultureInfo? culture = null);
    /// <summary>Formats a short-key template in the scope namespace using the active culture.</summary>
    string Format(string key, params object[] arguments);
}

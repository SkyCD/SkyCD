using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace SkyCD.UI.Localization;

/// <summary>Shared culture, formatting, and dynamically registered translation sources.</summary>
public interface ILocalizationService : INotifyPropertyChanged
{
    /// <summary>Gets the culture used by lookups and formatting.</summary>
    CultureInfo CurrentCulture { get; }
    /// <summary>Gets languages discovered from host language packs, including emergency English.</summary>
    IReadOnlyList<LanguagePack> GetAvailableLanguages();
    /// <summary>Applies a discovered code or legacy display name, falling back to English.</summary>
    void SetLanguage(string? language);
    /// <summary>Resolves a namespaced key with parent-culture and English fallback.</summary>
    string Get(string key, CultureInfo? culture = null);
    /// <summary>Formats a translated message using the active culture.</summary>
    string Format(string key, params object[] arguments);
    /// <summary>Changes the culture and invalidates existing UI bindings.</summary>
    void SetCulture(CultureInfo culture);
    /// <summary>Atomically adds or replaces a namespace's YAML catalogs.</summary>
    void Register(string namespaceName, SkyCD.SDK.Localization.ITranslationProvider provider);
    /// <summary>Removes a namespace and invalidates its bindings.</summary>
    bool Unregister(string namespaceName);
    /// <summary>Scoped short-key lookups within one translation namespace.</summary>
    ILocalizationScope ForNamespace(string namespaceName);
    /// <summary>Scoped lookups for a plugin id, mapped to its registered namespace.</summary>
    /// <remarks>Unknown ids fall back to the legacy <c>plugins.{id}</c> namespace.</remarks>
    ILocalizationScope ForPlugin(string pluginId);
    /// <summary>Records which namespace a plugin id resolves to.</summary>
    void RegisterPluginNamespace(string pluginId, string namespaceName);
}

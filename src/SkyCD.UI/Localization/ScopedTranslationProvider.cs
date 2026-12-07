using System.Collections.Generic;
using System.Collections.ObjectModel;
using SkyCD.SDK.Localization;

namespace SkyCD.UI.Localization;

/// <summary>Exposes live lookups in a host localization scope to plugin code.</summary>
public sealed class ScopedTranslationProvider(ILocalizationScope scope) : ITranslationProvider
{
    public string Get(string key) => scope.Get(key);

    public string Format(string key, params object[] arguments) => scope.Format(key, arguments);

    public IReadOnlyDictionary<string, string> GetTranslations() => ReadOnlyDictionary<string, string>.Empty;
}

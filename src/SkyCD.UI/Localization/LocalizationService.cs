using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using SkyCD.SDK.Localization;
using SmartFormat;
using SmartFormat.Core.Formatting;
using SmartFormat.Core.Parsing;
using YamlDotNet.Serialization;

namespace SkyCD.UI.Localization;

/// <summary>Namespaced YAML catalogs with parent-culture and English fallback.</summary>
public sealed partial class LocalizationService : ILocalizationService
{
    private readonly object gate = new();
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> sources = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Culture, string Key), Stack<string>> overriddenCoreValues = [];
    private readonly HashSet<(string Key, string Template)> reportedInvalidFormats = [];

    public static LocalizationService Current { get; } = new(userLanguageDirectory: Environment.GetEnvironmentVariable("SKYCD_I18N_DIRECTORY"));

    public LocalizationService(string? languageDirectory = null, string? userLanguageDirectory = null)
    {
        Register("core", new EmbeddedTranslationProvider());
        LoadLanguagePacks(languageDirectory ?? Path.Combine(AppContext.BaseDirectory, "Data", "i18n"));
        if (userLanguageDirectory is not null)
        {
            LoadLanguagePacks(userLanguageDirectory);
        }
    }

    public CultureInfo CurrentCulture { get; private set; } = CultureInfo.CurrentUICulture;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Get(key);

    public void SetCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        CurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Invalidate();
    }

    public string Get(string key, CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (gate)
        {
            return FindTranslations(key, culture ?? CurrentCulture).FirstOrDefault() ?? key;
        }
    }

    public string Format(string key, params object[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var culture = CurrentCulture;
        string[] candidates;
        lock (gate)
        {
            candidates = FindTranslations(key, culture).Distinct(StringComparer.Ordinal).ToArray();
        }

        foreach (var template in candidates)
        {
            try
            {
                return Smart.Format(culture, template, arguments);
            }
            catch (Exception exception) when (exception is ParsingErrors or FormattingException or FormatException)
            {
                bool report;
                lock (gate)
                {
                    report = reportedInvalidFormats.Add((key, template));
                }

                if (report)
                {
                    Trace.TraceWarning("Invalid translation format for '{0}' in culture '{1}' ({2}).",
                        key, culture.Name, exception.GetType().Name);
                }
            }
        }

        return key;
    }

    // Callers hold the gate while reading the translation tables.
    private IEnumerable<string> FindTranslations(string key, CultureInfo culture)
    {
        // Longest matching namespace lets reverse-domain plugin IDs coexist with core.
        var source = sources.Keys.Where(name => key.StartsWith(name + ".", StringComparison.Ordinal))
            .OrderByDescending(name => name.Length).FirstOrDefault();
        if (source is null)
        {
            yield break;
        }

        var catalogs = sources[source];
        var localKey = key[(source.Length + 1)..];
        for (var candidate = culture; !string.IsNullOrEmpty(candidate.Name); candidate = candidate.Parent)
        {
            foreach (var translation in FindCultureTranslations(candidate.Name))
            {
                yield return translation;
            }

            if (candidate.Name == "en")
            {
                yield break;
            }
        }

        foreach (var translation in FindCultureTranslations("en"))
        {
            yield return translation;
        }

        IEnumerable<string> FindCultureTranslations(string cultureName)
        {
            if (catalogs.TryGetValue(cultureName, out var values) && values.TryGetValue(localKey, out var value))
            {
                yield return value;
            }

            if (source == "core" && overriddenCoreValues.TryGetValue((cultureName, localKey), out var previousValues))
            {
                foreach (var previousValue in previousValues)
                {
                    yield return previousValue;
                }
            }
        }
    }

    public void Register(string namespaceName, ITranslationProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        ArgumentNullException.ThrowIfNull(provider);
        var catalogs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var deserializer = new DeserializerBuilder().WithDuplicateKeyChecking().Build();
        foreach (var (cultureName, yaml) in provider.GetTranslations())
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            var values = deserializer.Deserialize<Dictionary<string, string>>(yaml) ?? [];
            // A blank YAML value means untranslated; let the normal fallback resolve it.
            catalogs.Add(culture.Name, values.Where(pair => pair.Value is not null)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        }

        lock (gate)
        {
            sources[namespaceName] = catalogs;
            if (namespaceName == "core")
            {
                overriddenCoreValues.Clear();
            }
        }

        Invalidate();
    }

    public bool Unregister(string namespaceName)
    {
        bool removed;
        lock (gate)
        {
            removed = sources.Remove(namespaceName);
        }

        if (removed)
        {
            Invalidate();
        }

        return removed;
    }

    private void Invalidate()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
        // Avalonia's indexer node observes the CLR property name; other consumers use Item[].
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    private sealed class EmbeddedTranslationProvider : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations()
        {
            var assembly = typeof(LocalizationService).Assembly;
            const string prefix = "SkyCD.UI.Translations.";
            var translations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".yaml", StringComparison.Ordinal)))
            {
                var fileName = name[prefix.Length..^".yaml".Length];
                // The final dash separates the culture (including an optional region) from the catalog group.
                var separator = fileName.LastIndexOf('-');
                var culture = separator < 0 ? fileName : fileName[..separator];
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                translations[culture] = translations.GetValueOrDefault(culture, string.Empty) + "\n" + reader.ReadToEnd();
            }

            return translations;
        }
    }
}

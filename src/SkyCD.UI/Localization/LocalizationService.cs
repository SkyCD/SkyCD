using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using I18Next.Net;
using I18Next.Net.Backends;
using I18Next.Net.Plugins;
using I18Next.Net.TranslationTrees;
using I18Next.Net.Yaml;
using SkyCD.SDK.Localization;
using SmartFormat;
using SmartFormat.Core.Formatting;
using SmartFormat.Core.Parsing;
using YamlDotNet.Serialization;

namespace SkyCD.UI.Localization;

/// <summary>Namespaced YAML catalogs with parent-culture and English fallback.</summary>
public sealed partial class LocalizationService : ILocalizationService
{
    private readonly object registryGate = new();
    private readonly Dictionary<string, ProviderEntry> providers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> pluginNamespaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> coreOverlays = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Namespace, string Language)> unavailableNamespaces = [];
    private readonly Dictionary<(string Culture, string Key), Stack<string>> overriddenCoreValues = [];
    private readonly HashSet<(string Key, string Template)> reportedInvalidFormats = [];
    private readonly ProviderBackend backend;
    private readonly DefaultTranslator translator;
    private readonly I18NextNet i18n;

    public static LocalizationService Current { get; } = new(userLanguageDirectory: Environment.GetEnvironmentVariable("SKYCD_I18N_DIRECTORY"));

    public LocalizationService(string? languageDirectory = null, string? userLanguageDirectory = null)
    {
        backend = new ProviderBackend(this);
        translator = new DefaultTranslator(backend)
        {
            // Lookups stay literal: SmartFormat owns substitution, so i18next must not
            // touch {{ }} sequences (GenDesc ships "{{ extends }}" as template text).
            AllowInterpolation = false,
            AllowNesting = false,
        };
        i18n = new I18NextNet(backend, translator, null!)
        {
            Language = ToLanguageName(CultureInfo.CurrentUICulture),
        };
        i18n.SetFallbackLanguages("en");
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
        i18n.Language = ToLanguageName(culture);
        Invalidate();
    }

    public string Get(string key, CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!TrySplitKey(key, out var namespaceName, out var localKey))
        {
            return key;
        }

        var value = GetExplicit(namespaceName, localKey, culture);
        return string.Equals(value, localKey, StringComparison.Ordinal) ? key : value;
    }

    public string Format(string key, params object[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!TrySplitKey(key, out var namespaceName, out var localKey))
        {
            return key;
        }

        return FormatExplicit(namespaceName, localKey, key, arguments);
    }

    public ILocalizationScope ForNamespace(string namespaceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        return new LocalizationScope(this, namespaceName);
    }

    public ILocalizationScope ForPlugin(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        string namespaceName;
        lock (registryGate)
        {
            namespaceName = pluginNamespaces.GetValueOrDefault(pluginId) ?? "plugins." + pluginId;
        }

        return new LocalizationScope(this, namespaceName);
    }

    public void RegisterPluginNamespace(string pluginId, string namespaceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        lock (registryGate)
        {
            pluginNamespaces[pluginId] = namespaceName;
        }
    }

    internal string GetExplicit(string namespaceName, string localKey, CultureInfo? culture = null)
    {
        var value = i18n.T(ToLanguageName(culture ?? CurrentCulture), namespaceName, localKey, null);
        return string.Equals(value, localKey, StringComparison.Ordinal) ? localKey : value;
    }

    internal string FormatExplicit(string namespaceName, string localKey, string displayKey, params object[] arguments)
    {
        var culture = CurrentCulture;
        var language = ToLanguageName(culture);
        var template = i18n.T(language, namespaceName, localKey, null);

        foreach (var candidate in FormatCandidates(namespaceName, localKey, culture, language, template).Distinct(StringComparer.Ordinal))
        {
            try
            {
                return Smart.Format(culture, candidate, arguments);
            }
            catch (Exception exception) when (exception is ParsingErrors or FormattingException or FormatException)
            {
                bool report;
                lock (registryGate)
                {
                    report = reportedInvalidFormats.Add((displayKey, candidate));
                }

                if (report)
                {
                    Trace.TraceWarning("Invalid translation format for '{0}' in culture '{1}' ({2}).",
                        displayKey, culture.Name, exception.GetType().Name);
                }
            }
        }

        return displayKey;
    }

    // A template that fails to format falls back down the chain, exactly like a
    // missing key: each level's table first, then the pack values it replaced.
    // Lazy so the common single-template case never touches providers.
    private IEnumerable<string> FormatCandidates(
        string namespaceName, string localKey, CultureInfo culture, string language, string template)
    {
        if (!string.Equals(template, localKey, StringComparison.Ordinal))
        {
            yield return template;
        }

        foreach (var level in FallbackLevels(culture))
        {
            var table = ResolveLevelTable(namespaceName, level.Name, language);
            if (table is not null && table.TryGetValue(localKey, out var levelTemplate))
            {
                yield return levelTemplate;
            }

            if (namespaceName != "core")
            {
                continue;
            }

            List<string>? previousValues = null;
            lock (registryGate)
            {
                if (overriddenCoreValues.TryGetValue((level.Name, localKey), out var overwritten))
                {
                    previousValues = [.. overwritten];
                }
            }

            if (previousValues is not null)
            {
                foreach (var previousValue in previousValues)
                {
                    yield return previousValue;
                }
            }
        }
    }

    // Longest matching namespace lets reverse-domain plugin IDs coexist with core.
    private bool TrySplitKey(string key, out string namespaceName, out string localKey)
    {
        string? match;
        lock (registryGate)
        {
            match = providers.Keys.Where(name => key.StartsWith(name + ".", StringComparison.Ordinal))
                .OrderByDescending(name => name.Length).FirstOrDefault();
        }

        if (match is null)
        {
            namespaceName = string.Empty;
            localKey = string.Empty;
            return false;
        }

        namespaceName = match;
        localKey = key[(match.Length + 1)..];
        return true;
    }

    private static string ToLanguageName(CultureInfo culture) =>
        string.IsNullOrEmpty(culture.Name) ? "en" : culture.Name;

    private static IEnumerable<CultureInfo> FallbackLevels(CultureInfo culture)
    {
        for (var candidate = culture; !string.IsNullOrEmpty(candidate.Name); candidate = candidate.Parent)
        {
            yield return candidate;
            if (candidate.Name == "en")
            {
                yield break;
            }
        }

        yield return CultureInfo.GetCultureInfo("en");
    }

    public void Register(string namespaceName, ITranslationProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);
        ArgumentNullException.ThrowIfNull(provider);
        lock (registryGate)
        {
            providers[namespaceName] = new ProviderEntry(provider, providers.GetValueOrDefault(namespaceName)?.Current);
            unavailableNamespaces.RemoveWhere(entry => entry.Namespace == namespaceName);
            if (namespaceName == "core")
            {
                overriddenCoreValues.Clear();
            }
        }

        translator.ClearCache();
        Invalidate();
    }

    public bool Unregister(string namespaceName)
    {
        bool removed;
        lock (registryGate)
        {
            removed = providers.Remove(namespaceName);
            unavailableNamespaces.RemoveWhere(entry => entry.Namespace == namespaceName);
            foreach (var pluginId in pluginNamespaces.Where(pair => pair.Value == namespaceName).Select(pair => pair.Key).ToArray())
            {
                pluginNamespaces.Remove(pluginId);
            }
        }

        if (removed)
        {
            translator.ClearCache();
            Invalidate();
        }

        return removed;
    }

    private ProviderEntry? ResolveEntry(string namespaceName)
    {
        lock (registryGate)
        {
            return providers.GetValueOrDefault(namespaceName);
        }
    }

    private Dictionary<string, string>? ResolveCoreOverlay(string language)
    {
        lock (registryGate)
        {
            return coreOverlays.GetValueOrDefault(language);
        }
    }

    /// <summary>Merged table for exactly one language: provider first, pack overlay on top.</summary>
    /// <remarks>A provider that throws or serves unparsable YAML falls back to the
    /// provider it replaced; a provider that simply lacks the language does not.</remarks>
    private Dictionary<string, string>? ResolveLevelTable(string namespaceName, string level, string memoLanguage)
    {
        var entry = ResolveEntry(namespaceName);
        var overlay = namespaceName == "core" ? ResolveCoreOverlay(level) : null;
        if (entry is null)
        {
            return overlay;
        }

        Dictionary<string, string>? table;
        if (CheckUnavailable(namespaceName, memoLanguage))
        {
            table = ResolvePreviousLevelTable(entry.Previous, level);
        }
        else
        {
            table = ResolveCurrentLevelTable(namespaceName, entry, level, memoLanguage);
        }

        if (table is null)
        {
            return overlay;
        }

        if (overlay is not null)
        {
            // Pack values replace embedded ones within the same culture.
            foreach (var pair in overlay)
            {
                table[pair.Key] = pair.Value;
            }
        }

        return table;
    }

    private Dictionary<string, string>? ResolveCurrentLevelTable(
        string namespaceName, ProviderEntry entry, string level, string memoLanguage)
    {
        // Plugin code runs outside the registry gate, as before.
        string? yaml = null;
        var failed = false;
        try
        {
            yaml = entry.Current.GetCatalog(level);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.TraceWarning("Ignoring invalid '{0}' translations for culture '{1}': {2}",
                namespaceName, level, exception.Message);
            failed = true;
        }

        Dictionary<string, string>? table = null;
        if (yaml is not null)
        {
            try
            {
                table = ParseFlatYaml(yaml);
            }
            catch (Exception exception) when (exception is YamlDotNet.Core.YamlException or ArgumentException)
            {
                Trace.TraceWarning("Ignoring invalid '{0}' translations for culture '{1}': {2}",
                    namespaceName, level, exception.Message);
                failed = true;
            }
        }

        if (!failed)
        {
            return table;
        }

        ReportUnavailable(namespaceName, memoLanguage);
        return ResolvePreviousLevelTable(entry.Previous, level);
    }

    private static Dictionary<string, string>? ResolvePreviousLevelTable(ITranslationProvider? previous, string level)
    {
        if (previous is null)
        {
            return null;
        }

        try
        {
            var yaml = previous.GetCatalog(level);
            return yaml is null ? null : ParseFlatYaml(yaml);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.TraceWarning("Ignoring invalid previous translations for culture '{0}': {1}",
                level, exception.Message);
            return null;
        }
    }

    private bool CheckUnavailable(string namespaceName, string language)
    {
        lock (registryGate)
        {
            return unavailableNamespaces.Contains((namespaceName, language));
        }
    }

    private void ReportUnavailable(string namespaceName, string language)
    {
        lock (registryGate)
        {
            unavailableNamespaces.Add((namespaceName, language));
        }
    }

    private static Dictionary<string, string> ParseFlatYaml(string yaml)
    {
        var deserializer = new DeserializerBuilder().WithDuplicateKeyChecking().Build();
        var parsed = deserializer.Deserialize<Dictionary<string, object?>>(yaml);
        var flat = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parsed is not null)
        {
            // Nested maps are the i18next document shape (dialog.location.save). A blank
            // value means untranslated; let the normal fallback resolve it.
            FlattenYaml(parsed, prefix: null, flat);
        }

        return flat;
    }

    private static void FlattenYaml(IDictionary<string, object?> node, string? prefix, Dictionary<string, string> flat)
    {
        foreach (var pair in node)
        {
            var key = prefix is null ? pair.Key : prefix + "." + pair.Key;
            switch (pair.Value)
            {
                case null:
                    break;
                case string text:
                    flat.Add(key, text);
                    break;
                case IDictionary<object, object> children:
                    FlattenYaml(ToStringKeyMap(children), key, flat);
                    break;
                default:
                    throw new ArgumentException($"Translation '{key}' must be a string or a nested map.");
            }
        }
    }

    private static Dictionary<string, object?> ToStringKeyMap(IDictionary<object, object> children)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var child in children)
        {
            if (child.Key is not string key)
            {
                throw new ArgumentException("Translation map keys must be strings.");
            }

            map.Add(key, child.Value);
        }

        return map;
    }

    private static string SerializeFlatYaml(IReadOnlyDictionary<string, string> values)
    {
        var serializer = new SerializerBuilder().Build();
        return serializer.Serialize(values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
    }

    private void Invalidate()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
        // Avalonia's indexer node observes the CLR property name; other consumers use Item[].
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    /// <summary>Short-key lookups bound to one translation namespace.</summary>
    private sealed class LocalizationScope(LocalizationService owner, string namespaceName) : ILocalizationScope
    {
        public string Get(string key, CultureInfo? culture = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            return owner.GetExplicit(namespaceName, key, culture);
        }

        public string Format(string key, params object[] arguments)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            return owner.FormatExplicit(namespaceName, key, key, arguments);
        }
    }

    /// <summary>Current provider plus the one it replaced, for failure fallback.</summary>
    private sealed class ProviderEntry(ITranslationProvider current, ITranslationProvider? previous)
    {
        public ITranslationProvider Current = current;
        public ITranslationProvider? Previous = previous;
    }

    /// <summary>Serves registered provider YAML to the translator one language namespace at a time.</summary>
    private sealed class ProviderBackend(LocalizationService owner) : ITranslationBackend
    {
        public Task<ITranslationTree?> LoadNamespaceAsync(string language, string @namespace)
        {
            if (owner.CheckUnavailable(@namespace, language))
            {
                return Task.FromResult<ITranslationTree?>(null);
            }

            string? yaml;
            try
            {
                yaml = owner.ResolveNamespaceYaml(@namespace, language);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                // Plugin content stays isolated: a broken catalog falls back instead of failing lookups.
                Trace.TraceWarning("Ignoring invalid '{0}' translations for culture '{1}': {2}",
                    @namespace, language, exception.Message);
                owner.ReportUnavailable(@namespace, language);
                return Task.FromResult<ITranslationTree?>(null);
            }

            if (yaml is null)
            {
                owner.ReportUnavailable(@namespace, language);
                return Task.FromResult<ITranslationTree?>(null);
            }

            try
            {
                return Task.FromResult<ITranslationTree?>(YamlTranslationReader.Read(yaml, @namespace));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                Trace.TraceWarning("Ignoring invalid '{0}' translations for culture '{1}': {2}",
                    @namespace, language, exception.Message);
                owner.ReportUnavailable(@namespace, language);
                return Task.FromResult<ITranslationTree?>(null);
            }
        }
    }

    private string? ResolveNamespaceYaml(string namespaceName, string language)
    {
        // The translator asks per language; the backend merges that language with its
        // parents (exact wins), mirroring the old requested-then-parent chain.
        Dictionary<string, string>? merged = null;
        foreach (var candidate in LanguageCandidates(language))
        {
            var table = ResolveLevelTable(namespaceName, candidate, language);
            if (table is null)
            {
                continue;
            }

            merged ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in table)
            {
                merged.TryAdd(pair.Key, pair.Value);
            }
        }

        return merged is null || merged.Count == 0 ? null : SerializeFlatYaml(merged);
    }

    private static IEnumerable<string> LanguageCandidates(string language)
    {
        var current = language;
        while (true)
        {
            yield return current;
            var separator = current.LastIndexOfAny(['-', '_']);
            if (separator <= 0)
            {
                yield break;
            }

            current = current[..separator];
        }
    }

    private sealed class EmbeddedTranslationProvider : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations()
        {
            var assembly = typeof(LocalizationService).Assembly;
            const string prefix = "SkyCD.UI.Translations.";
            var merged = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".yaml", StringComparison.Ordinal)))
            {
                var fileName = name[prefix.Length..^".yaml".Length];
                // The final dash separates the culture (including an optional region) from the catalog group.
                var separator = fileName.LastIndexOf('-');
                var culture = separator < 0 ? fileName : fileName[..separator];
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                if (!merged.TryGetValue(culture, out var flat))
                {
                    flat = new Dictionary<string, string>(StringComparer.Ordinal);
                    merged[culture] = flat;
                }

                // Each embedded file is its own document. Shared roots such as window: must merge as flat keys.
                foreach (var pair in ParseFlatYaml(reader.ReadToEnd()))
                {
                    flat.Add(pair.Key, pair.Value);
                }
            }

            return merged.ToDictionary(
                pair => pair.Key,
                pair => SerializeFlatYaml(pair.Value),
                StringComparer.OrdinalIgnoreCase);
        }
    }
}

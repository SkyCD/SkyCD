using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.Core;

namespace SkyCD.UI.Localization;

public sealed partial class LocalizationService
{
    private readonly Dictionary<string, LanguagePack> languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new("en", "English", "🇬🇧")
    };

    public IReadOnlyList<LanguagePack> GetAvailableLanguages() => languages.Values
        .OrderBy(language => language.CultureCode == "en" ? 0 : 1)
        .ThenBy(language => language.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();

    public void SetLanguage(string? language)
    {
        var match = GetAvailableLanguages().FirstOrDefault(pack =>
            string.Equals(pack.CultureCode, language, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(pack.DisplayName, language, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(CultureInfo.GetCultureInfo(pack.CultureCode).EnglishName, language, StringComparison.OrdinalIgnoreCase));
        if (match is null && !string.IsNullOrWhiteSpace(language))
        {
            Trace.TraceWarning("Language pack '{0}' is unavailable; using English.", language);
        }

        SetCulture(CultureInfo.GetCultureInfo(match?.CultureCode ?? "en"));
    }

    /// <summary>Loads additional language packs over the existing catalogs.</summary>
    public void AddLanguagePacks(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        LoadLanguagePacks(directory);
        lock (registryGate)
        {
            unavailableNamespaces.RemoveWhere(entry => entry.Namespace == "core");
        }

        translator.ClearCache();
        Invalidate();
    }

    private void LoadLanguagePacks(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (var path in Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                try
                {
                    var culture = CultureInfo.GetCultureInfo(Path.GetFileName(path));
                    if (string.IsNullOrEmpty(culture.Name))
                    {
                        continue;
                    }

                    var values = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var file in Directory.EnumerateFiles(path, "*.yaml").OrderBy(file => file, StringComparer.Ordinal))
                    {
                        var catalog = ParseFlatYaml(File.ReadAllText(file));
                        foreach (var pair in catalog)
                        {
                            values.Add(pair.Key, pair.Value);
                        }
                    }

                    if (!values.Any(pair => !pair.Key.StartsWith('_') && !string.IsNullOrWhiteSpace(pair.Value)))
                    {
                        continue;
                    }

                    var displayName = values.GetValueOrDefault("_name");
                    var flag = values.GetValueOrDefault("_flag");
                    var embedded = ParseEmbeddedCore(culture.Name);
                    lock (registryGate)
                    {
                        if (!coreOverlays.TryGetValue(culture.Name, out var overlay))
                        {
                            overlay = new Dictionary<string, string>(StringComparer.Ordinal);
                            coreOverlays[culture.Name] = overlay;
                        }

                        foreach (var pair in values.Where(pair => !pair.Key.StartsWith('_') && !string.IsNullOrWhiteSpace(pair.Value)))
                        {
                            if (overlay.TryGetValue(pair.Key, out var previousValue))
                            {
                                PushOverriddenValue(culture.Name, pair.Key, previousValue);
                            }
                            else if (embedded.TryGetValue(pair.Key, out var embeddedValue))
                            {
                                PushOverriddenValue(culture.Name, pair.Key, embeddedValue);
                            }

                            overlay[pair.Key] = pair.Value;
                        }
                    }

                    languages.TryGetValue(culture.Name, out var previous);
                    languages[culture.Name] = new LanguagePack(culture.Name,
                        displayName ?? previous?.DisplayName ?? culture.EnglishName,
                        flag ?? previous?.Flag ?? CultureFlags.ForCulture(culture.Name));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or YamlException or ArgumentException)
                {
                    Trace.TraceWarning("Ignoring invalid language pack '{0}': {1}", path, exception.Message);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Cannot read language directory '{0}': {1}", directory, exception.Message);
        }
    }

    private Dictionary<string, string> ParseEmbeddedCore(string cultureName)
    {
        var provider = ResolveEntry("core")?.Current;
        if (provider is null)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        string? yaml;
        try
        {
            yaml = provider(cultureName);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Trace.TraceWarning("Ignoring invalid core translations for culture '{0}': {1}", cultureName, exception.Message);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (yaml is null)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            return ParseFlatYaml(yaml);
        }
        catch (Exception exception) when (exception is YamlException or ArgumentException)
        {
            Trace.TraceWarning("Ignoring invalid core translations for culture '{0}': {1}", cultureName, exception.Message);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void PushOverriddenValue(string cultureName, string key, string previousValue)
    {
        var entry = (cultureName, key);
        if (!overriddenCoreValues.TryGetValue(entry, out var overwritten))
        {
            overwritten = new Stack<string>();
            overriddenCoreValues.Add(entry, overwritten);
        }

        overwritten.Push(previousValue);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #1130: only the English catalog was verified, so Lithuanian lost keys silently and the
/// fallback rendered English text. These tests compare every shipped catalog pair and every
/// TextKeys/UiKeys constant against both cultures.
/// </summary>
public sealed class TranslationParityTests
{
    private static readonly Regex CatalogEntry = new(
        "^\\s*(?<key>[A-Za-z0-9_][A-Za-z0-9_.\\-]*):\\s*(?<value>.*)$",
        RegexOptions.Compiled);

    [Fact]
    public void LithuanianCatalog_HasTheSameKeysAsEnglishCatalog()
    {
        var violations = new List<string>();
        var englishFiles = TranslationFiles("en");
        var lithuanianFiles = TranslationFiles("lt");
        foreach (var (name, english) in englishFiles)
        {
            if (!lithuanianFiles.TryGetValue(name, out var lithuanian))
            {
                violations.Add($"{name}: no Lithuanian counterpart");
                continue;
            }

            violations.AddRange(english.Keys
                .Where(key => !lithuanian.ContainsKey(key))
                .Select(key => $"{name}: '{key}' is missing from Lithuanian"));
            violations.AddRange(lithuanian.Keys
                .Where(key => !english.ContainsKey(key))
                .Select(key => $"{name}: '{key}' exists only in Lithuanian and is never shown"));
            violations.AddRange(lithuanian
                .Where(pair => string.IsNullOrWhiteSpace(pair.Value))
                .Select(pair => $"{name}: '{pair.Key}' has no Lithuanian text"));
        }

        violations.AddRange(lithuanianFiles.Keys.Except(englishFiles.Keys, StringComparer.Ordinal)
            .Select(name => $"{name}: no English counterpart"));
        Assert.Empty(violations);
    }

    [Fact]
    public void KeyConstants_AreCoveredByBothShippedCatalogs()
    {
        var english = AllEntries("en");
        var lithuanian = AllEntries("lt");
        var violations = new List<string>();
        foreach (var (type, field, key) in ConstantKeys())
        {
            var catalogKey = key[(key.IndexOf('.') + 1)..];
            if (!english.ContainsKey(catalogKey))
            {
                violations.Add($"{type.Name}.{field}: '{key}' has no English catalog entry");
            }

            if (!lithuanian.ContainsKey(catalogKey))
            {
                violations.Add($"{type.Name}.{field}: '{key}' has no Lithuanian catalog entry");
            }
        }

        Assert.Empty(violations);
    }

    private static IEnumerable<(Type Type, string Field, string Key)> ConstantKeys() =>
        new[] { typeof(UiKeys), typeof(AppUiKeys), typeof(TextKeys) }
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => (type, field.Name, Assert.IsType<string>(field.GetValue(null)))));

    private static Dictionary<string, string> AllEntries(string culture) =>
        TranslationFiles(culture)
            .Where(file => !file.Key.EndsWith("-Controls.yaml", StringComparison.Ordinal))
            .SelectMany(file => file.Value)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static Dictionary<string, string> ReadEntries(IEnumerable<string> lines)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        var parents = new List<(int Indent, string Key)>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            var match = CatalogEntry.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var indent = line.TakeWhile(character => character == ' ').Count();
            while (parents.Count > 0 && parents[^1].Indent >= indent)
            {
                parents.RemoveAt(parents.Count - 1);
            }

            var key = match.Groups["key"].Value;
            var value = match.Groups["value"].Value.Trim();
            var dotted = parents.Count == 0
                ? key
                : string.Join('.', parents.Select(parent => parent.Key).Append(key));
            var isMap = value.Length == 0;
            var isBlock = value is "|" or "|-" or ">" or ">-";
            if (isMap)
            {
                parents.Add((indent, key));
                continue;
            }

            entries[dotted] = isBlock ? value : match.Groups["value"].Value;
        }

        return entries;
    }

    private static Dictionary<string, Dictionary<string, string>> TranslationFiles(string culture)
    {
        var source = Path.Combine(FindRepoRoot(), "src");
        var catalogs = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var project in new[] { "SkyCD.Presentation", "SkyCD.App" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(source, project, "Translations"), culture + "-*.yaml"))
            {
                catalogs.Add(project + Path.GetFileName(file)[2..], ReadEntries(File.ReadLines(file)));
            }
        }

        var assembly = typeof(UiKeys).Assembly;
        var prefix = "SkyCD.UI.Translations." + culture;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix + "-", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            catalogs.Add("SkyCD.UI" + name[prefix.Length..], ReadEntries(reader.ReadToEnd().Split('\n')));
        }

        Assert.Contains("SkyCD.UI-Controls.yaml", catalogs.Keys);
        return catalogs;
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}

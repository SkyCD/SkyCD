using System;
using System.Collections.Generic;
using System.IO;
using SkyCD.Presentation.Exceptions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace SkyCD.Presentation.About;

/// <summary>
/// Loads the About dialog "Thanks!" credits from the embedded <c>About/thanks.yaml</c> catalog
/// (issue #2758) so adding or reordering a credit is a data-only change.
/// </summary>
public static class AboutThanksCatalog
{
    private const string ResourceName = "SkyCD.Presentation.About.thanks.yaml";

    private static IReadOnlyList<AboutThanksEntry>? cached;

    /// <summary>Credits to render: websites first, then people, in catalog order.</summary>
    public static IReadOnlyList<AboutThanksEntry> Load() => cached ??= ReadEmbedded();

    internal static IReadOnlyList<AboutThanksEntry> Load(Stream yaml) => Build(yaml);

    private static IReadOnlyList<AboutThanksEntry> ReadEmbedded()
    {
        using var stream = typeof(AboutThanksCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidThanksCatalogException();
        return Build(stream);
    }

    private static IReadOnlyList<AboutThanksEntry> Build(Stream yaml)
    {
        ThanksCatalogDocument document;
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();
            using var reader = new StreamReader(yaml);
            document = deserializer.Deserialize<ThanksCatalogDocument>(reader)
                       ?? throw new InvalidThanksCatalogException();
        }
        catch (InvalidThanksCatalogException)
        {
            throw;
        }
        catch
        {
            throw new InvalidThanksCatalogException();
        }

        var entries = new List<AboutThanksEntry>();
        AddSection(entries, document.Websites);
        AddSection(entries, document.People);
        return entries.Count == 0 ? throw new InvalidThanksCatalogException() : entries;
    }

    private static void AddSection(List<AboutThanksEntry> entries, List<ThanksCatalogEntry>? section)
    {
        if (section is null)
        {
            return;
        }

        foreach (var entry in section)
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.DescriptionKey))
            {
                throw new InvalidThanksCatalogException();
            }

            entries.Add(new AboutThanksEntry(
                entry.Name,
                string.IsNullOrWhiteSpace(entry.Url) ? null : entry.Url,
                entry.Glyph ?? string.Empty,
                entry.DescriptionKey));
        }
    }

    private sealed class ThanksCatalogDocument
    {
        public List<ThanksCatalogEntry>? Websites { get; set; }

        public List<ThanksCatalogEntry>? People { get; set; }
    }

    private sealed class ThanksCatalogEntry
    {
        public string? Name { get; set; }

        public string? Url { get; set; }

        public string? Glyph { get; set; }

        public string? DescriptionKey { get; set; }
    }
}

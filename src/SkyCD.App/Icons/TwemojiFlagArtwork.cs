using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.UI.Localization;

namespace SkyCD.App.Icons;

/// <summary>
/// Paints any country flag of the Twemoji set (issue #2607). IconifyBundle materialises only the icons a
/// compile-time member access names, which would keep the language picker to the flags this release happens
/// to list; the pack assembly also embeds its complete icon table, so flags are read from there and a
/// language pack a user drops in paints its own flag without a new release.
/// </summary>
internal static class TwemojiFlagArtwork
{
    // An implementation detail of IconifyBundle.Twemoji, not part of its documented API. Missing or renamed
    // here, every flag falls back to the globe, which the coverage test below fails on instead.
    private const string IconDataResource = "IconifyBundle.icondata";
    private const string PackPrefix = "twemoji";

    private static readonly Lazy<DrawingImage> Globe = new(() => IconifyArtwork.Create(Twemoji.GlobeWithMeridians));
    private static readonly Lazy<IReadOnlyDictionary<string, Icon>> Flags = new(LoadFlags);
    private static readonly ConcurrentDictionary<string, DrawingImage> Painted = new(StringComparer.Ordinal);

    /// <summary>The flag a flag emoji paints, or the globe when it names no country of the set.</summary>
    public static DrawingImage Paint(string? flag) =>
        ResolveIcon(flag) is { } icon
            ? Painted.GetOrAdd(icon.Name, _ => IconifyArtwork.Create(icon))
            : Globe.Value;

    /// <summary>The flag artwork a flag emoji names, or null when the set carries no such country.</summary>
    internal static Icon? ResolveIcon(string? flag) =>
        CultureFlags.RegionFromFlag(flag) is { } region && IconNameOf(region) is { } name
            ? Flags.Value.GetValueOrDefault(name)
            : null;

    /// <summary>The Twemoji icon name of an alpha-2 region code, or null when the code names no region.</summary>
    internal static string? IconNameOf(string region)
    {
        // Globalization data can use different English names for the two Congos.
        if (region == "CD")
        {
            return "flag-congo-kinshasa";
        }

        if (region == "CG")
        {
            return "flag-congo-brazzaville";
        }

        try
        {
            return "flag-" + Slug(new RegionInfo(region).EnglishName);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The icon-name spelling of a country name: diacritics folded, ampersands spelled out, and the
    /// punctuation the names carry ("St.", "(Keeling)", "d'Ivoire") dropped rather than turned into a
    /// separator, which is how the set spells them.
    /// </summary>
    private static string Slug(string countryName)
    {
        var folded = new string(countryName.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .ToArray())
            .Normalize(NormalizationForm.FormC)
            .ToLowerInvariant()
            .Replace("&", " and ")
            .Replace(".", string.Empty)
            .Replace("'", string.Empty)
            .Replace("’", string.Empty)
            .Replace("(", string.Empty)
            .Replace(")", string.Empty);

        var slug = new StringBuilder(folded.Length);
        foreach (var character in folded)
        {
            slug.Append(char.IsAsciiLetterOrDigit(character) ? character : '-');
        }

        return string.Join('-', slug.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
    }

    private static IReadOnlyDictionary<string, Icon> LoadFlags()
    {
        var flags = new Dictionary<string, Icon>(StringComparer.Ordinal);
        using var stream = typeof(Twemoji).Assembly.GetManifestResourceStream(IconDataResource);
        if (stream is null)
        {
            return flags;
        }

        // One pass over the whole table keeps just the flags: the icon lines are tab separated, so a line
        // that does not name a flag is skipped without being parsed.
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var fields = line.Split('\t');
            if (fields.Length < 4 || !fields[0].StartsWith("flag-", StringComparison.Ordinal))
            {
                continue;
            }

            if (int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) &&
                int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var height))
            {
                flags[fields[0]] = new Icon(PackPrefix, fields[0], fields[3], width, height);
            }
        }

        return flags;
    }
}

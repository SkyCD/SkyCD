using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.Lookup.Twemoji;
using SkyCD.UI.Localization;

namespace SkyCD.App.Icons;

/// <summary>Resolves the Twemoji flag for a language pack's country.</summary>
internal static class TwemojiFlagArtwork
{
    /// <summary>The flag a flag emoji paints, or the globe when it names no country of the set.</summary>
    public static IImage Paint(string? flag) =>
        ResolveIcon(flag) is { } icon
            ? IconArtworkResolver.Create(icon)
            : IconArtworkResolver.GetTwemoji("globe-with-meridians", static () => Twemoji.GlobeWithMeridians);

    /// <summary>The flag artwork a flag emoji names, or null when the set carries no such country.</summary>
    internal static Icon? ResolveIcon(string? flag) =>
        CultureFlags.RegionFromFlag(flag) is { } region && IconNameOf(region) is { } name
            ? TwemojiAssetCatalog.FindByName(name)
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
}

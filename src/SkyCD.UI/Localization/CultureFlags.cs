using System;
using System.Globalization;
using System.Text;

namespace SkyCD.UI.Localization;

/// <summary>
/// Flag emoji for a culture, and the region a flag emoji names (issue #2607). A flag emoji is a pair of
/// regional indicator symbols, so both directions are arithmetic over the ISO 3166-1 alpha-2 code a culture
/// carries and no country table has to be kept in step with the languages users add.
/// </summary>
public static class CultureFlags
{
    /// <summary>The flag of a language that names no region.</summary>
    public const string Unknown = "🌐";

    private const int FirstRegionalIndicator = 0x1F1E6;
    private const int LastRegionalIndicator = 0x1F1FF;

    /// <summary>The flag emoji a culture code names, or <see cref="Unknown"/> when it names no region.</summary>
    public static string ForCulture(string? cultureCode) =>
        RegionFromCulture(cultureCode) is { } region ? ForRegion(region) : Unknown;

    /// <summary>The flag emoji of an ISO 3166-1 alpha-2 region code.</summary>
    public static string ForRegion(string region)
    {
        ArgumentException.ThrowIfNullOrEmpty(region);
        var flag = new StringBuilder(region.Length * 2);
        foreach (var letter in region.ToUpperInvariant())
        {
            flag.Append(char.ConvertFromUtf32(FirstRegionalIndicator + letter - 'A'));
        }

        return flag.ToString();
    }

    /// <summary>The alpha-2 region a culture code names, or null when it names none.</summary>
    public static string? RegionFromCulture(string? cultureCode)
    {
        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return null;
        }

        try
        {
            // A neutral culture that no region claims ("en", "zh-Hans") throws, which is the answer: the
            // language has no country to point at, so it keeps the fallback flag.
            return new RegionInfo(cultureCode).TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The alpha-2 region a flag emoji encodes, or null when the text is not exactly one flag.</summary>
    public static string? RegionFromFlag(string? flag)
    {
        if (string.IsNullOrEmpty(flag))
        {
            return null;
        }

        Span<char> code = stackalloc char[2];
        var written = 0;
        foreach (var rune in flag.EnumerateRunes())
        {
            if (rune.Value is < FirstRegionalIndicator or > LastRegionalIndicator || written == code.Length)
            {
                return null;
            }

            code[written++] = (char)('A' + rune.Value - FirstRegionalIndicator);
        }

        return written == code.Length ? new string(code) : null;
    }
}

using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal sealed record LocationSearchResult(
    string? CountryCode, string? City, string Address, double Latitude, double Longitude)
{
    public bool Matches(string country, string city, string address) =>
        string.Equals(CountryCode, country, StringComparison.OrdinalIgnoreCase) &&
        SameWords(City, city) && SameWords(Address, address);

    // Keep every address token, including the house number. Accept punctuation and house-number ordering differences.
    private static bool SameWords(string? candidate, string requested)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var comparer = compare.GetStringComparer(CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        static string[] Words(string value) =>
            Regex.Matches(value, @"[\p{L}\p{M}\p{Nd}]+").Select(match => match.Value).ToArray();

        var expected = Words(requested);
        return expected.Length > 0 && Words(candidate).Order(comparer).SequenceEqual(expected.Order(comparer), comparer);
    }
}

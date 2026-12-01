using System;
using System.Linq;
using System.Text.Json;

namespace SkyCD.Plugin.OnlineMetadata.Models;

internal sealed record TaggedMediaQuery(string? Identifier, string? Title, string? Creator)
{
    internal string Serialize() => JsonSerializer.Serialize(this);

    internal static TaggedMediaQuery? Parse(string? query) =>
        string.IsNullOrWhiteSpace(query) ? null : JsonSerializer.Deserialize<TaggedMediaQuery>(query);

    internal static string? Isbn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (text.StartsWith("urn:isbn:", StringComparison.OrdinalIgnoreCase)) text = text[9..];
        if (text.StartsWith("isbn:", StringComparison.OrdinalIgnoreCase)) text = text[5..];
        var isbn = string.Concat(text.Where(character => character != '-' && !char.IsWhiteSpace(character)))
            .ToUpperInvariant();
        if (isbn.Length == 10 && isbn[..9].All(char.IsAsciiDigit) &&
            (char.IsAsciiDigit(isbn[9]) || isbn[9] == 'X'))
        {
            var digits = isbn[..9].Select((digit, index) => (digit - '0') * (10 - index));
            if ((digits.Sum() + (isbn[9] == 'X' ? 10 : isbn[9] - '0')) % 11 != 0)
            {
                return null;
            }

            var prefix = "978" + isbn[..9];
            var checkDigit = (10 - Isbn13Checksum(prefix) % 10) % 10;
            return prefix + (char)('0' + checkDigit);
        }

        if (isbn.Length == 13 && isbn.All(char.IsAsciiDigit) &&
            (isbn.StartsWith("978", StringComparison.Ordinal) || isbn.StartsWith("979", StringComparison.Ordinal)))
        {
            return Isbn13Checksum(isbn) % 10 == 0 ? isbn : null;
        }

        return null;
    }

    private static int Isbn13Checksum(string digits) =>
        digits.Select((digit, index) => (digit - '0') * (index % 2 == 0 ? 1 : 3)).Sum();
}

using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Humanizer;

namespace SkyCD.Formatting;

/// <summary>Parses and converts byte quantities with binary unit prefixes.</summary>
public static partial class ByteSizeParser
{
    /// <summary>Parses an amount and a binary unit into a nonnegative whole-byte count.</summary>
    public static bool TryParseBytes(
        string? amount,
        string? unit,
        out long bytes,
        NumberStyles numberStyles = NumberStyles.AllowDecimalPoint,
        MidpointRounding rounding = MidpointRounding.ToEven,
        bool clampOverflow = false,
        IFormatProvider? formatProvider = null,
        bool unknownUnitAsBytes = false,
        bool allowIecUnits = true)
    {
        bytes = 0;
        var multiplier = GetByteMultiplier(unit, allowIecUnits);
        if ((multiplier is null && !unknownUnitAsBytes) ||
            !double.TryParse(amount, numberStyles, formatProvider ?? CultureInfo.InvariantCulture, out var value) ||
            double.IsNaN(value) || value < 0)
        {
            return false;
        }

        var rounded = Math.Round(value * (multiplier ?? 1), rounding);
        if (!clampOverflow && (!double.IsFinite(rounded) || rounded >= (double)long.MaxValue))
        {
            return false;
        }

        bytes = long.CreateSaturating(rounded);
        return true;
    }

    /// <summary>Parses a nonnegative amount and unit with exact decimal arithmetic and rounds to whole bytes.</summary>
    public static bool TryParseExactBytes(string text, out long bytes)
    {
        bytes = 0;
        var match = ExactSize().Match(text.Trim());
        if (!match.Success || !decimal.TryParse(match.Groups["number"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        var multiplier = match.Groups["unit"].Value.ToUpperInvariant() switch
        {
            "BITS" => (decimal)ByteSize.FromBits(1).Bytes,
            var unit => (decimal)(GetByteMultiplier(unit, allowIecUnits: true) ?? 1)
        };
        if (value > long.MaxValue / multiplier)
        {
            return false;
        }

        bytes = (long)decimal.Round(value * multiplier, 0, MidpointRounding.ToEven);
        return true;
    }

    /// <summary>Parses a byte count or a suffixed quantity using comma or dot decimal separators.</summary>
    public static bool TryParseLocalizedBytes(
        string? text, out long bytes, bool clampOverflow = false, bool unknownUnitAsBytes = false,
        bool allowIecUnits = true)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out bytes))
        {
            return true;
        }

        var match = LocalizedSize().Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        var number = match.Groups["number"].Value.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        return TryParseBytes(NormalizeNumber(number), match.Groups["unit"].Value, out bytes,
            clampOverflow: clampOverflow, unknownUnitAsBytes: unknownUnitAsBytes, allowIecUnits: allowIecUnits);
    }

    private static string NormalizeNumber(string number)
    {
        var comma = number.LastIndexOf(',');
        if (comma < 0)
        {
            return number;
        }

        return number.LastIndexOf('.') > comma
            ? number.Replace(",", string.Empty, StringComparison.Ordinal)
            : number.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
    }

    private static double? GetByteMultiplier(string? unit, bool allowIecUnits) =>
        unit?.Trim().ToUpperInvariant() switch
        {
            null or "" or "B" or "BYTE" or "BYTES" => 1,
            "KB" or "K" => 1.Kilobytes().Bytes,
            "MB" or "M" => 1.Megabytes().Bytes,
            "GB" or "G" => 1.Gigabytes().Bytes,
            "TB" or "T" => 1.Terabytes().Bytes,
            "KIB" when allowIecUnits => 1.Kilobytes().Bytes,
            "MIB" when allowIecUnits => 1.Megabytes().Bytes,
            "GIB" when allowIecUnits => 1.Gigabytes().Bytes,
            "TIB" when allowIecUnits => 1.Terabytes().Bytes,
            _ => null
        };

    [GeneratedRegex(@"^(?<number>\d+(?:[.,]\d+)?)\s*(?<unit>Bits|Bytes|B|KB|MB|GB|TB)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExactSize();

    [GeneratedRegex(@"^(?<number>[0-9.,\s]+)\s*(?<unit>[a-zA-Z]+)$")]
    private static partial Regex LocalizedSize();
}

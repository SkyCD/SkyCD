using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Humanizer;

namespace SkyCD.Formatting;

/// <summary>Parses and converts byte quantities with binary unit prefixes.</summary>
public static partial class CatalogSizeParsing
{
    /// <summary>Parses a nonnegative number and a binary unit, treating unknown units as bytes.</summary>
    public static bool TryParseBytes(
        string? amount,
        string? unit,
        out long bytes,
        NumberStyles numberStyles = NumberStyles.AllowDecimalPoint,
        MidpointRounding rounding = MidpointRounding.ToEven,
        bool clampOverflow = false)
    {
        bytes = 0;
        if (!double.TryParse(amount, numberStyles, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            return false;
        }

        var rounded = Math.Round(ConvertBinaryBytes(value, unit), rounding);
        if (!clampOverflow && (!double.IsFinite(rounded) || rounded >= 9_223_372_036_854_775_808d))
        {
            return false;
        }

        bytes = long.CreateSaturating(rounded);
        return true;
    }

    private static double ConvertBinaryBytes(double amount, string? unit) => NormalizeUnit(unit) switch
    {
        "KB" => amount.Kilobytes().Bytes,
        "MB" => amount.Megabytes().Bytes,
        "GB" => amount.Gigabytes().Bytes,
        "TB" => amount.Terabytes().Bytes,
        _ => amount
    };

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
            "KB" => (decimal)1.Kilobytes().Bytes,
            "MB" => (decimal)1.Megabytes().Bytes,
            "GB" => (decimal)1.Gigabytes().Bytes,
            "TB" => (decimal)1.Terabytes().Bytes,
            _ => 1m
        };
        if (value > long.MaxValue / multiplier)
        {
            return false;
        }

        bytes = (long)decimal.Round(value * multiplier, 0, MidpointRounding.ToEven);
        return true;
    }

    /// <summary>Reads bytes or a unit-suffixed amount with comma or dot decimal separators.</summary>
    public static long ParseExport(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        var match = ExportSize().Match(trimmed);
        if (match.Success)
        {
            var number = match.Groups["number"].Value.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
            var unit = match.Groups["unit"].Value.ToUpperInvariant();
            if (TryParseBytes(NormalizeNumber(number), NormalizeUnit(unit, iec: false), out var bytes, clampOverflow: true))
            {
                return bytes;
            }
        }

        return long.TryParse(NonDigits().Replace(trimmed, string.Empty), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var rawBytes) ? rawBytes : 0;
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

    private static string NormalizeUnit(string? unit, bool iec = true) =>
        unit?.Trim().ToUpperInvariant() switch
        {
            "KB" or "K" => "KB",
            "MB" or "M" => "MB",
            "GB" or "G" => "GB",
            "TB" or "T" => "TB",
            "KIB" when iec => "KB",
            "MIB" when iec => "MB",
            "GIB" when iec => "GB",
            "TIB" when iec => "TB",
            _ => "B"
        };

    [GeneratedRegex(@"^(?<number>\d+(?:[.,]\d+)?)\s*(?<unit>Bits|Bytes|B|KB|MB|GB|TB)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExactSize();

    [GeneratedRegex(@"^(?<number>[0-9.,\s]+)\s*(?<unit>[a-zA-Z]+)$")]
    private static partial Regex ExportSize();

    [GeneratedRegex(@"[^\d]")]
    private static partial Regex NonDigits();
}

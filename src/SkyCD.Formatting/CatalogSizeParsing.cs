using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Humanizer;

namespace SkyCD.Formatting;

/// <summary>Reads size fields from third-party catalog exports.</summary>
public static partial class CatalogSizeParsing
{
    /// <summary>Reads a NeoFinder size, including localized units and grouped whole bytes.</summary>
    public static long ParseNeoFinder(string? text) => ParseExport(text, neoFinder: true);

    /// <summary>Reads a DiskCatalogMaker or WinCatalog size.</summary>
    public static long ParseExport(string? text) => ParseExport(text, neoFinder: false);

    /// <summary>Reads a CdCat size, rounding fractional bytes away from zero.</summary>
    public static long ParseCdCat(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes))
        {
            return Math.Max(0, bytes);
        }

        var match = CdCatSize().Match(trimmed);
        if (!match.Success)
        {
            return 0;
        }

        var number = match.Groups["number"].Value.Replace(',', '.');
        var unit = NormalizeUnit(match.Groups["unit"].Value, iec: true);
        return ByteSize.TryParse($"{number} {unit}", CultureInfo.InvariantCulture, out var size)
            ? long.CreateSaturating(Math.Round(size.Bytes, MidpointRounding.AwayFromZero))
            : 0;
    }

    /// <summary>Reads the separate amount and unit fields from a GCstar item.</summary>
    public static long ParseGCstar(string? amount, string? unit)
    {
        if (!double.TryParse(amount?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            return 0;
        }

        var bytes = NormalizeUnit(unit, iec: true) switch
        {
            "KB" => value.Kilobytes().Bytes,
            "MB" => value.Megabytes().Bytes,
            "GB" => value.Gigabytes().Bytes,
            "TB" => value.Terabytes().Bytes,
            _ => value
        };

        return long.CreateSaturating(bytes);
    }

    /// <summary>Reads an exact size field from a legacy SCD catalog.</summary>
    public static bool TryParseLegacyScd(string text, out long bytes)
    {
        bytes = 0;
        var match = LegacyScdSize().Match(text.Trim());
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
        // Reject oversized metadata without losing the original path.
        if (value > long.MaxValue / multiplier) return false;
        bytes = (long)decimal.Round(value * multiplier, 0, MidpointRounding.ToEven);
        return true;
    }

    private static long ParseExport(string? text, bool neoFinder)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        var match = (neoFinder ? NeoFinderSize() : ExportSize()).Match(trimmed);
        if (match.Success)
        {
            var number = match.Groups["number"].Value.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
            var unit = match.Groups["unit"].Value.ToUpperInvariant();
            if (neoFinder && unit is ("B" or "BYTE" or "BYTES") &&
                GroupedBytes().IsMatch(number) &&
                long.TryParse(number, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var bytes))
            {
                return bytes;
            }

            var suffix = NormalizeUnit(unit, neoFinder: neoFinder);
            if (ByteSize.TryParse($"{NormalizeNumber(number)} {suffix}", CultureInfo.InvariantCulture, out var size))
            {
                return (long)Math.Round(size.Bytes);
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

    private static string NormalizeUnit(string? unit, bool iec = false, bool neoFinder = false) =>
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
            "KO" or "KIO" when neoFinder => "KB",
            "MO" or "MIO" when neoFinder => "MB",
            "GO" when neoFinder => "GB",
            "TO" when neoFinder => "TB",
            _ => "B"
        };

    [GeneratedRegex(@"^(?<number>\d+(?:[.,]\d+)?)\s*(?<unit>Bits|Bytes|B|KB|MB|GB|TB)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LegacyScdSize();

    [GeneratedRegex(@"^(?<number>[0-9.,\s]+)\s*(?<unit>[a-zA-Z]+)$")]
    private static partial Regex ExportSize();

    [GeneratedRegex(@"^(?<number>[0-9.,\s]+)\s*(?<unit>[a-zA-Zµ]+)$")]
    private static partial Regex NeoFinderSize();

    [GeneratedRegex(@"^(?<number>[\d.,]+)\s*(?<unit>[a-zA-Z]*)$")]
    private static partial Regex CdCatSize();

    [GeneratedRegex(@"^[0-9]{1,3}(,[0-9]{3})+$")]
    private static partial Regex GroupedBytes();

    [GeneratedRegex(@"[^\d]")]
    private static partial Regex NonDigits();
}

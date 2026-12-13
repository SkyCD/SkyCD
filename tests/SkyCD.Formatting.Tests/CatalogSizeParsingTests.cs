using System;
using System.Globalization;
using SkyCD.Formatting;
using Xunit;

namespace SkyCD.Formatting.Tests;

public sealed class CatalogSizeParsingTests
{
    [Theory]
    [InlineData("1054 GB", 1_131_723_882_496L)]
    [InlineData("1,048.5 KB", 1_073_664L)]
    [InlineData("1.048,5 KB", 1_073_664L)]
    [InlineData("9,007,199,254,740,993", 9_007_199_254_740_993L)]
    [InlineData("0.5 B", 0L)]
    public void ParseExport_PreservesGroupingAndRounding(string input, long expected) =>
        Assert.Equal(expected, CatalogSizeParsing.ParseExport(input));

    [Theory]
    [InlineData("0.5", "B", NumberStyles.AllowDecimalPoint, MidpointRounding.ToEven, 0L)]
    [InlineData("0.5", "B", NumberStyles.AllowDecimalPoint, MidpointRounding.AwayFromZero, 1L)]
    [InlineData("2", "GiB", NumberStyles.AllowDecimalPoint, MidpointRounding.ToEven, 2_147_483_648L)]
    [InlineData("1.5e-1", "k", NumberStyles.Float, MidpointRounding.ToZero, 153L)]
    [InlineData("12.9", "unknown", NumberStyles.Float, MidpointRounding.ToZero, 12L)]
    public void TryParseBytes_AppliesTheCallersNumberStyleAndRounding(
        string amount, string unit, NumberStyles style, MidpointRounding rounding, long expected)
    {
        Assert.True(CatalogSizeParsing.TryParseBytes(amount, unit, out var bytes, style, rounding));
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void TryParseBytes_ClampsOverflowWhenRequested()
    {
        Assert.False(CatalogSizeParsing.TryParseBytes("99999999999999", "TB", out _));
        Assert.True(CatalogSizeParsing.TryParseBytes("99999999999999", "TB", out var bytes, clampOverflow: true));
        Assert.Equal(long.MaxValue, bytes);
    }

    [Theory]
    [InlineData("1,50181961 GB", 1_612_566_527L)]
    [InlineData("4 Bits", 0L)]
    [InlineData("12 Bits", 2L)]
    [InlineData("9007199254740993 Bytes", 9_007_199_254_740_993L)]
    public void TryParseExactBytes_PreservesExactDecimalConversion(string input, long expected)
    {
        Assert.True(CatalogSizeParsing.TryParseExactBytes(input, out var bytes));
        Assert.Equal(expected, bytes);
    }
}

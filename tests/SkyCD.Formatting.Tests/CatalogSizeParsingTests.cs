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
    [InlineData("1054 GO", 1_131_723_882_496L)]
    [InlineData("9,307 bytes", 9307L)]
    [InlineData("—", 0L)]
    public void ParseNeoFinder_PreservesLocalizedUnitsAndWholeBytes(string input, long expected) =>
        Assert.Equal(expected, CatalogSizeParsing.ParseNeoFinder(input));

    [Theory]
    [InlineData("0,5 B", 1L)]
    [InlineData("2 GiB", 2_147_483_648L)]
    [InlineData("99999999999999 TB", long.MaxValue)]
    public void ParseCdCat_PreservesRoundingAndSaturation(string input, long expected) =>
        Assert.Equal(expected, CatalogSizeParsing.ParseCdCat(input));

    [Theory]
    [InlineData("1.5e-1", "k", 153L)]
    [InlineData("1054", " GiB ", 1_131_723_882_496L)]
    [InlineData("12.9", "unknown", 12L)]
    [InlineData("1,054", "GB", 0L)]
    public void ParseGCstar_PreservesSplitFields(string amount, string unit, long expected) =>
        Assert.Equal(expected, CatalogSizeParsing.ParseGCstar(amount, unit));

    [Theory]
    [InlineData("1,50181961 GB", 1_612_566_527L)]
    [InlineData("4 Bits", 0L)]
    [InlineData("12 Bits", 2L)]
    [InlineData("9007199254740993 Bytes", 9_007_199_254_740_993L)]
    public void TryParseLegacyScd_PreservesExactDecimalConversion(string input, long expected)
    {
        Assert.True(CatalogSizeParsing.TryParseLegacyScd(input, out var bytes));
        Assert.Equal(expected, bytes);
    }
}

using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public class CultureFlagsTests
{
    [Theory]
    [InlineData("lt", "🇱🇹")]
    [InlineData("pl", "🇵🇱")]
    [InlineData("lt-LT", "🇱🇹")]
    [InlineData("en-GB", "🇬🇧")]
    [InlineData("en-US", "🇺🇸")]
    [InlineData("fr-CA", "🇨🇦")]
    public void ForCulture_DerivesTheFlagFromTheRegionOfTheCulture(string cultureCode, string flag)
        => Assert.Equal(flag, CultureFlags.ForCulture(cultureCode));

    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("klingon")]
    [InlineData(" ")]
    [InlineData(null)]
    public void ForCulture_OfALanguageNoRegionClaims_KeepsTheFallback(string? cultureCode)
        => Assert.Equal(CultureFlags.Unknown, CultureFlags.ForCulture(cultureCode));

    [Theory]
    [InlineData("🇱🇹", "LT")]
    [InlineData("🇬🇧", "GB")]
    [InlineData("🇵🇱", "PL")]
    public void RegionFromFlag_ReadsTheCodeTheEmojiEncodes(string flag, string region)
        => Assert.Equal(region, CultureFlags.RegionFromFlag(flag));

    [Theory]
    [InlineData("🌐")]
    [InlineData("🇱🇹🇵🇱")]
    [InlineData("🇱")]
    [InlineData("LT")]
    [InlineData("")]
    [InlineData(null)]
    public void RegionFromFlag_OfAnythingButOneFlag_IsNull(string? flag)
        => Assert.Null(CultureFlags.RegionFromFlag(flag));

    [Fact]
    public void ForRegion_RoundTripsThroughTheFlagEmoji()
        => Assert.Equal("PL", CultureFlags.RegionFromFlag(CultureFlags.ForRegion("pl")));
}

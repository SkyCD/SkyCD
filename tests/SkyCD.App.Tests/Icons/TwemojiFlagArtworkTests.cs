using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkyCD.App.Icons;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class TwemojiFlagArtworkTests
{
    [Theory]
    [InlineData("🇱🇹", "flag-lithuania")]
    [InlineData("🇬🇧", "flag-united-kingdom")]
    [InlineData("🇵🇱", "flag-poland")]
    [InlineData("🇹🇷", "flag-turkiye")]
    [InlineData("🇦🇬", "flag-antigua-and-barbuda")]
    [InlineData("🇨🇼", "flag-curacao")]
    [InlineData("🇻🇮", "flag-us-virgin-islands")]
    [InlineData("🇨🇩", "flag-congo-kinshasa")]
    [InlineData("🇨🇬", "flag-congo-brazzaville")]
    [InlineData("🇧🇶", "flag-caribbean-netherlands")]
    [InlineData("🇨🇻", "flag-cape-verde")]
    [InlineData("🇭🇰", "flag-hong-kong-sar-china")]
    [InlineData("🇰🇷", "flag-south-korea")]
    [InlineData("🇲🇲", "flag-myanmar-burma")]
    [InlineData("🇩🇬", "flag-diego-garcia")]
    [InlineData("🇪🇦", "flag-ceuta-and-melilla")]
    [InlineData("🇪🇭", "flag-western-sahara")]
    [InlineData("🇮🇨", "flag-canary-islands")]
    public void ResolveIcon_NamesTheShippedFlagArtwork(string flag, string iconName)
        => Assert.Equal(iconName, TwemojiFlagArtwork.ResolveIcon(flag)?.Name);

    [Theory]
    [InlineData("🌐")]
    [InlineData("🇿🇿")]
    [InlineData("🇱🇹🇵🇱")]
    [InlineData("LT")]
    [InlineData("")]
    [InlineData(null)]
    public void ResolveIcon_WithoutExactlyOneCountryFlag_IsNull(string? flag)
        => Assert.Null(TwemojiFlagArtwork.ResolveIcon(flag));

    // Guard against changes to the icon pack's embedded table. Platforms can enumerate different regions.
    [Fact]
    public void EveryRegionThePlatformNames_ResolveToShippedFlagArtwork()
    {
        var unresolved = RegionCodes()
            .Where(code => TwemojiFlagArtwork.ResolveIcon(CultureFlags.ForRegion(code)) is null)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(unresolved);
    }

    private static IEnumerable<string> RegionCodes() =>
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name).TwoLetterISORegionName)
            .Where(code => code.Length == 2 && code.All(char.IsAsciiLetterUpper))
            .Distinct(StringComparer.Ordinal);
}

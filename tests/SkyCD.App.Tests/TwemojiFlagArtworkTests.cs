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

    // The icon table this reads is an implementation detail of IconifyBundle.Twemoji, so an upgrade that
    // renames icons or drops the resource has to fail here rather than quietly globe every language. The
    // four territories listed carry no flag in the set and keep the globe.
    [Fact]
    public void EveryRegionThePlatformNames_ResolveToShippedFlagArtwork()
    {
        string[] withoutFlag = ["DG", "EA", "EH", "IC"];

        var unresolved = RegionCodes()
            .Where(code => TwemojiFlagArtwork.ResolveIcon(CultureFlags.ForRegion(code)) is null)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(withoutFlag, unresolved);
    }

    private static IEnumerable<string> RegionCodes() =>
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name).TwoLetterISORegionName)
            .Where(code => code.Length == 2 && code.All(char.IsAsciiLetterUpper))
            .Distinct(StringComparer.Ordinal);
}

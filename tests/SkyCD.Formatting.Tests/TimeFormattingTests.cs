using System;
using System.Globalization;
using SkyCD.Formatting;
using Xunit;

namespace SkyCD.Formatting.Tests;

public class TimeFormattingTests
{
    [Fact]
    public void FormatAboutDialogDuration_NegativeValue_IsClampedToZero()
    {
        WithCulture("en", () =>
        {
            var text = TimeFormatting.FormatAboutDialogDuration(TimeSpan.FromMinutes(-1));

            Assert.Equal("0 seconds", text);
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_UsesCompositeUnits_ForLongDurations()
    {
        WithCulture("en", () =>
        {
            var text = TimeFormatting.FormatAboutDialogDuration(
                TimeSpan.FromDays(1) + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(3));

            Assert.Equal("1 day 2 hours 3 minutes", text);
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_Zero_ReturnsZeroSeconds()
    {
        WithCulture("en", () =>
        {
            Assert.Equal("0 seconds", TimeFormatting.FormatAboutDialogDuration(TimeSpan.Zero));
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_SecondsOnly_ReturnsSeconds()
    {
        WithCulture("en", () =>
        {
            Assert.Equal("45 seconds", TimeFormatting.FormatAboutDialogDuration(TimeSpan.FromSeconds(45)));
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_MinutesAndSeconds_ReturnsBothUnits()
    {
        WithCulture("en", () =>
        {
            var text = TimeFormatting.FormatAboutDialogDuration(TimeSpan.FromSeconds(90));

            Assert.Equal("1 minute 30 seconds", text);
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_HoursAndMinutes_OmitsZeroSeconds()
    {
        WithCulture("en", () =>
        {
            var text = TimeFormatting.FormatAboutDialogDuration(
                TimeSpan.FromHours(2) + TimeSpan.FromMinutes(30));

            Assert.Equal("2 hours 30 minutes", text);
        });
    }

    [Fact]
    public void FormatAboutDialogDuration_NonEnglishCulture_RendersLocalizedUnits()
    {
        string? english = null;
        WithCulture("en", () =>
        {
            english = TimeFormatting.FormatAboutDialogDuration(
                TimeSpan.FromDays(1) + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(3));
        });

        string? localized = null;
        WithCulture("de", () =>
        {
            localized = TimeFormatting.FormatAboutDialogDuration(
                TimeSpan.FromDays(1) + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(3));
        });

        Assert.False(string.IsNullOrEmpty(localized));
        Assert.NotEqual(english, localized);
    }

    private static void WithCulture(string name, Action action)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(name);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }
}

using System;
using SkyCD.Formatting;
using Xunit;

namespace SkyCD.Formatting.Tests;

public class TimeFormattingTests
{
    [Fact]
    public void FormatAboutDialogDuration_NegativeValue_IsClampedToZero()
    {
        var text = TimeFormatting.FormatAboutDialogDuration(TimeSpan.FromMinutes(-1));

        Assert.Equal("0 seconds", text);
    }

    [Fact]
    public void FormatAboutDialogDuration_UsesCompositeUnits_ForLongDurations()
    {
        var text = TimeFormatting.FormatAboutDialogDuration(
            TimeSpan.FromDays(1) + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(3));

        Assert.Equal("1 day 2 hours 3 minutes", text);
    }
}

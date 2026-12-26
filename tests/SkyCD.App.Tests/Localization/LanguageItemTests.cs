using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class LanguageItemTests
{
    [Fact]
    public void DisplayText_LeadsWithTheFlagOfTheLanguage()
    {
        var language = new LanguageItem("Lithuanian", CultureFlags.ForCulture("lt")) { CultureCode = "lt" };

        Assert.Equal("🇱🇹", language.Flag);
        Assert.Equal("🇱🇹 Lithuanian", language.DisplayText);
        Assert.Equal("lt", language.CultureCode);
    }
}

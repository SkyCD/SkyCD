using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliTextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveHelp_PassesBlankTextThrough(string? text) =>
        Assert.Equal(text, CliText.ResolveHelp(text));

    [Fact]
    public void CliCatalogTranslator_ResolvesPluginAttributeKeysFromTheSharedCatalog()
    {
        var localizer = new LocalizationService();
        localizer.Register("plugins.example", language => language == "en" ? "description: Plugin command" : null);

        var i18n = CliCatalogTranslator.CreateI18Next(localizer);

        Assert.True(i18n.Exists("plugins.example.description"));
        Assert.Equal("Plugin command", i18n.T("plugins.example.description"));
    }

    [Fact]
    public void CliCatalogTranslator_LeavesUnknownFrameworkResourcesUntranslated() =>
        Assert.False(CliCatalogTranslator.CreateI18Next(LocalizationService.Current).Exists("definitely-not-a-cli-resource"));
}

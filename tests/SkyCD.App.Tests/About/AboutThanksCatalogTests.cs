using System.Globalization;
using System.IO;
using System.Linq;
using SkyCD.Presentation.About;
using SkyCD.Presentation.Exceptions;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #2758: the About dialog "Thanks!" credits live in an embedded YAML catalog with a
/// websites section and a people section instead of hardcoded XAML.
/// </summary>
public sealed class AboutThanksCatalogTests
{
    [Fact]
    public void EmbeddedCatalog_ListsWebsitesThenPeopleInCatalogOrder()
    {
        var entries = AboutThanksCatalog.Load();

        Assert.Equal(5, entries.Count);
        Assert.Equal(
            ["Freeware-base.de", "SourceForge.net", "Softpedia", "GBiT", "doc. V. Slivickas"],
            entries.Select(entry => entry.Name).ToArray());
    }

    [Fact]
    public void EmbeddedCatalog_WebsitesCarryUrls_PeopleDoNot()
    {
        var entries = AboutThanksCatalog.Load();

        Assert.Equal("https://www.freeware-base.de/heim-und-hobby/verwaltung/skycd", entries[0].Url);
        Assert.Equal("https://sourceforge.net/projects/skycd/", entries[1].Url);
        Assert.Equal("https://www.softpedia.com/get/Others/File-CD-DVD-Catalog/SkyCD.shtml", entries[2].Url);
        Assert.Null(entries[3].Url);
        Assert.Null(entries[4].Url);
        Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Glyph)));
    }

    [Fact]
    public void EmbeddedCatalog_EveryDescriptionKeyResolvesInBothShippedLanguages()
    {
        var entries = AboutThanksCatalog.Load();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            foreach (var cultureName in new[] { "en", "lt" })
            {
                localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
                Assert.All(entries, entry =>
                {
                    var text = localization.Get(entry.DescriptionKey);
                    Assert.NotEqual(entry.DescriptionKey, text);
                    Assert.False(string.IsNullOrWhiteSpace(text));
                });
            }
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Fact]
    public void Load_ThrowsInvalidThanksCatalogException_OnMissingOrMalformedData()
    {
        Assert.Throws<InvalidThanksCatalogException>(() => AboutThanksCatalog.Load(Yaml(string.Empty)));
        Assert.Throws<InvalidThanksCatalogException>(() => AboutThanksCatalog.Load(Yaml("websites:\n  - url: \"https://example.com\"\n")));
        Assert.Throws<InvalidThanksCatalogException>(() => AboutThanksCatalog.Load(Yaml("websites: [unclosed\n")));
    }

    private static Stream Yaml(string text)
    {
        var stream = new MemoryStream();
        var writer = new StreamWriter(stream, leaveOpen: true);
        writer.Write(text);
        writer.Flush();
        stream.Position = 0;
        return stream;
    }
}

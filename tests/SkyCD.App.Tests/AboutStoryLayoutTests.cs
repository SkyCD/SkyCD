using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AboutStoryLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void Overview_KeepsTheAuthorContactWithoutDuplicatingHelpLinks()
    {
        var overview = Tabs()[0];
        var markup = overview.ToString();
        Assert.Contains("UiKeys.AboutOverview", (string?)overview.Attribute("Header"), StringComparison.Ordinal);
        foreach (var key in new[] { "AboutStoryWhat", "AboutStoryOrigin", "AboutStoryRewrite", "AboutStoryAuthorName" })
        {
            Assert.Contains("UiKeys." + key, markup, StringComparison.Ordinal);
        }

        var link = Assert.Single(overview.Descendants(Avalonia + "HyperlinkButton"));
        Assert.Equal("mailto:skycd@mekdrop.name", (string?)link.Attribute("Tag"));
        Assert.Equal("OnOpenRepositoryUrl", (string?)link.Attribute("Click"));
    }

    [Fact]
    public void Thanks_CreditsFivePeopleAndSites_AndLinksToTheirSkyCdPages()
    {
        var thanks = Tabs()[1];
        var markup = thanks.ToString();
        Assert.Contains("UiKeys.AboutStoryThanks", (string?)thanks.Attribute("Header"), StringComparison.Ordinal);
        foreach (var key in new[] { "AboutStoryThanksFreewareBase", "AboutStoryThanksSourceForge", "AboutStoryThanksSoftpedia", "AboutStoryThanksGbit", "AboutStoryThanksSlivickas" })
        {
            Assert.Contains("UiKeys." + key, markup, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("AboutStoryThanksAndYou", markup, StringComparison.Ordinal);
        var links = thanks.Descendants(Avalonia + "HyperlinkButton").ToArray();
        Assert.Equal(3, links.Length);
        Assert.Contains(links, link => (string?)link.Attribute("Tag") == "https://www.freeware-base.de/heim-und-hobby/verwaltung/skycd");
        Assert.Contains(links, link => (string?)link.Attribute("Tag") == "https://sourceforge.net/projects/skycd/");
        var softpedia = Assert.Single(links, link => (string?)link.Attribute("Content") == "Softpedia");
        Assert.Equal("https://www.softpedia.com/get/Others/File-CD-DVD-Catalog/SkyCD.shtml", (string?)softpedia.Attribute("Tag"));
        Assert.All(links, link => Assert.Equal("OnOpenRepositoryUrl", (string?)link.Attribute("Click")));
    }

    private static XElement[] Tabs()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
        {
            current = current.Parent;
        }

        Assert.NotNull(current);
        return XDocument.Load(Path.Combine(current.FullName, "src", "SkyCD.App", "Views", "AboutWindow.axaml"))
            .Descendants(Avalonia + "TabItem").ToArray();
    }
}

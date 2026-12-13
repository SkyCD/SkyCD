using SkyCD.Presentation.Localization;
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
        Assert.Contains("AppUiKeys.AboutOverview", (string?)overview.Attribute("Header"), StringComparison.Ordinal);
        foreach (var key in new[] { "AboutStoryWhat", "AboutStoryOrigin", "AboutStoryRewrite", "AboutStoryAuthorName" })
        {
            Assert.Contains("UiKeys." + key, markup, StringComparison.Ordinal);
        }

        var link = Assert.Single(overview.Descendants(Avalonia + "HyperlinkButton"));
        Assert.Equal("mailto:skycd@mekdrop.name", (string?)link.Attribute("Tag"));
        Assert.Equal("OnOpenRepositoryUrl", (string?)link.Attribute("Click"));
    }

    [Fact]
    public void Thanks_RendersCreditsFromTheViewModelCatalog_NotHardcodedMarkup()
    {
        var thanks = Tabs()[1];
        var markup = thanks.ToString();
        Assert.Contains("AppUiKeys.AboutStoryThanks", (string?)thanks.Attribute("Header"), StringComparison.Ordinal);

        // The heading/intro stay localized; the credit cards are generated from data (issue #2758).
        Assert.Contains("AppUiKeys.AboutThanksHeading", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.AboutThanksIntro", markup, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding ThanksCredits}\"", markup, StringComparison.Ordinal);

        // No credit is hardcoded in markup any more.
        Assert.DoesNotContain("Freeware-base.de", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("SourceForge.net", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Softpedia", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("GBiT", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Slivickas", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AboutStoryThanksFreewareBase", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AboutStoryThanksAndYou", markup, StringComparison.Ordinal);

        var links = thanks.Descendants(Avalonia + "HyperlinkButton").ToArray();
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

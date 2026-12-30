using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #997: the plugin detail Overview tabs rely on the shared card TabControl inset from #1000 and
/// present a missing description as a secondary caption in both the installed and marketplace panes.
/// </summary>
public sealed class OptionsPluginDetailTabPresentationTests
{
    private static readonly XNamespace Xaml2006 = "http://schemas.microsoft.com/winfx/2006/xaml";
    [Fact]
    public void SharedPluginDetailTabs_RelyOnTheCardInset()
    {
        var tabs = GetDetailTabs();
        AssertSharedInsetTheme();
        Assert.Null(tabs.Attribute("Padding"));
        Assert.Null(tabs.Attribute("Margin"));

        var overview = tabs.Elements().First(element => element.Name.LocalName == "TabItem");
        Assert.DoesNotContain(overview.DescendantsAndSelf(),
            element => element.Attribute("Padding") is not null || element.Attribute("Margin") is not null);
    }

    [Fact]
    public void SharedOverview_ShowsAMissingDescriptionAsASecondaryCaption()
    {
        var overview = GetDetailTabs().Elements().First(element => element.Name.LocalName == "TabItem");
        var description = Assert.Single(overview.Descendants(),
            element => (string?)element.Attribute(Xaml2006 + "Name") == "PluginDescription");
        Assert.Null(description.Attribute("Classes"));

        var placeholder = Assert.Single(overview.Descendants(),
            element => (string?)element.Attribute(Xaml2006 + "Name") == "EmptyPluginDescription");
        Assert.Contains("AppUiKeys.NoPluginDescription", (string?)placeholder.Attribute("Text"));
        Assert.Equal("caption", (string?)placeholder.Attribute("Classes"));
        Assert.Equal("{DynamicResource ThemeForegroundLowBrush}", (string?)placeholder.Attribute("Foreground"));
        Assert.Equal("Wrap", (string?)placeholder.Attribute("TextWrapping"));
    }

    private static void AssertSharedInsetTheme()
    {
        var styles = ReadRepoFile("src", "SkyCD.UI", "Styles", "TabControlStyles.axaml");
        var document = XDocument.Parse(styles);

        var cardTheme = Assert.Single(document.Descendants(),
            element => element.Name.LocalName == "ControlTheme" &&
                       (string?)element.Attribute(Xaml2006 + "Key") == "CardTabControlTheme");
        Assert.Contains(cardTheme.Elements().OfType<XElement>(),
            setter => setter.Name.LocalName == "Setter" &&
                      (string?)setter.Attribute("Property") == "Padding" &&
                      (string?)setter.Attribute("Value") == "{DynamicResource SkyInsetMd}");

        Assert.Contains(document.Descendants(),
            element => element.Name.LocalName == "Style" &&
                       (string?)element.Attribute("Selector") == "TabControl[TabStripPlacement=Top]" &&
                       element.Descendants().Any(setter =>
                           (string?)setter.Attribute("Property") == "Theme" &&
                           (string?)setter.Attribute("Value") == "{StaticResource CardTabControlTheme}"));
    }

    private static XElement GetDetailTabs()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Options", "PluginDetailsView.axaml");
        return Assert.Single(XDocument.Parse(xaml).Descendants(),
            element => element.Name.LocalName == "TabControl");
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var root = FindRepoRoot();
        return File.ReadAllText(Path.Combine([root, .. parts]));
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ErrorForegroundContrastTests
{
    [Theory]
    [InlineData("Light", "#FFFFFF")]
    [InlineData("Dark", "#282828")]
    public void ValidationErrorForeground_MeetsNormalTextContrastInEachTheme(string theme, string background)
    {
        var tokensPath = Path.Combine(FindRepoRoot(), "src", "SkyCD.App", "Styles", "DesignTokens.axaml");
        var document = XDocument.Load(tokensPath);
        XNamespace avalonia = "https://github.com/avaloniaui";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var themeDictionaries = document
            .Descendants(avalonia + "ResourceDictionary.ThemeDictionaries")
            .Single();
        var themeDictionary = themeDictionaries
            .Elements(avalonia + "ResourceDictionary")
            .Single(dictionary => (string?)dictionary.Attribute(xaml + "Key") == theme);
        var foreground = themeDictionary
            .Elements(avalonia + "SolidColorBrush")
            .Single(brush => (string?)brush.Attribute(xaml + "Key") == "SkyErrorForeground");
        var color = (string?)foreground.Attribute("Color");

        Assert.False(string.IsNullOrWhiteSpace(color));
        Assert.True(
            ContrastRatio(color!, background) >= 4.5,
            $"{theme} validation error color {color} must reach 4.5:1 against {background}.");
    }

    private static double ContrastRatio(string first, string second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var brighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (brighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string color)
    {
        var red = Convert.ToInt32(color.Substring(1, 2), 16) / 255d;
        var green = Convert.ToInt32(color.Substring(3, 2), 16) / 255d;
        var blue = Convert.ToInt32(color.Substring(5, 2), 16) / 255d;

        static double Linearize(double channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

        return (0.2126 * Linearize(red)) + (0.7152 * Linearize(green)) + (0.0722 * Linearize(blue));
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

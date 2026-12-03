using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

/// <summary>
/// Guards that the plugin's contributed Locations page follows the shared Options list pattern:
/// a right-aligned glyph action row, a bordered table with a bold header row and divided rows.
/// </summary>
public sealed class LocationsViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void LocationsView_ActionRow_UsesGlyphAddAndDeleteWithTooltips()
    {
        var document = XDocument.Parse(ReadView());

        var actions = Assert.Single(document.Descendants(Avalonia + "StackPanel"),
            panel => (string?)panel.Attribute("HorizontalAlignment") == "Right" &&
                     panel.Elements(Avalonia + "Button").Any(button =>
                         (string?)button.Attribute("Command") == "{Binding AddLocationCommand}"));
        Assert.Equal("Right", (string?)actions.Attribute("HorizontalAlignment"));

        foreach (var (command, tooltip, content) in new[]
                 {
                     ("AddLocationCommand", "AddLocationTooltip", "+"),
                     ("DeleteLocationCommand", "DeleteLocationTooltip", "-")
                 })
        {
            var button = Assert.Single(actions.Elements(Avalonia + "Button"),
                element => (string?)element.Attribute("Command") == $"{{Binding {command}}}");
            Assert.Equal(content, (string?)button.Attribute("Content"));
            Assert.Equal("icon-action", (string?)button.Attribute("Classes"));
            Assert.Equal("28", (string?)button.Attribute("Height"));
            Assert.Equal("{DynamicResource SkyFontSubtitle}", (string?)button.Attribute("FontSize"));
            Assert.Contains($"LocationsKeys.{tooltip}", (string?)button.Attribute("ToolTip.Tip"), StringComparison.Ordinal);
            Assert.Equal((string?)button.Attribute("ToolTip.Tip"), (string?)button.Attribute("AutomationProperties.Name"));
        }

        Assert.Contains(actions.Elements(Avalonia + "Button"),
            button => (string?)button.Attribute("Command") == "{Binding MergeLocationsCommand}");
    }

    [Fact]
    public void LocationsView_UsesSharedGridCellsForNamesAndUsage()
    {
        var document = XDocument.Parse(ReadView());
        XNamespace grids = "clr-namespace:SkyCD.UI.Controls.Grids;assembly=SkyCD.UI";
        var table = Assert.Single(document.Descendants(grids + "SkyGrid"));
        Assert.Equal("{Binding Locations}", (string?)table.Attribute("ItemsSource"));

        var headers = Assert.Single(table.Elements(grids + "SkyGrid.Header"))
            .Descendants(Avalonia + "TextBlock")
            .Select(text => (string?)text.Attribute("Text"));
        Assert.Contains(headers, text => text?.Contains("LocationsKeys.LocationName", StringComparison.Ordinal) == true);
        Assert.Contains(headers, text => text?.Contains("LocationsKeys.UsageColumn", StringComparison.Ordinal) == true);

        var cells = Assert.Single(table.Descendants(Avalonia + "DataTemplate"))
            .Descendants(Avalonia + "Border").ToArray();
        Assert.Equal(2, cells.Length);
        Assert.Equal("grid-cell", (string?)cells[0].Attribute("Classes"));
        Assert.Empty(table.Descendants(Avalonia + "TextBox"));
        Assert.Single(cells[0].Elements(Avalonia + "TextBlock"),
            text => (string?)text.Attribute("Text") == "{Binding Name}");
        Assert.Equal("grid-cell last", (string?)cells[1].Attribute("Classes"));
        Assert.Single(cells[1].Elements(Avalonia + "TextBlock"),
            text => (string?)text.Attribute("Text") == "{Binding UsageText}");
    }

    [Fact]
    public void LocationsView_KeepsLiteralTypographyAndSpacingOutOfTheMarkup()
    {
        var markup = ReadView();

        Assert.DoesNotMatch(new Regex("(FontSize|Spacing|RowSpacing|ColumnSpacing)=\"[0-9.]+\""), markup);
        Assert.DoesNotMatch(new Regex("(Margin|Padding)=\"[0-9.]+\""), markup);
    }

    private static string ReadView() =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "Plugins", "SkyCD.Plugin.Feature.Locations", "Views", "LocationsView.axaml"));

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

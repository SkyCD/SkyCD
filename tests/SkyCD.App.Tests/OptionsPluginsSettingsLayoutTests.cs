using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Guards that the Plugins → Settings repository list follows the shared Options list pattern:
/// right-aligned list actions, a bordered list with a bold header row and divided rows.
/// </summary>
public sealed class OptionsPluginsSettingsLayoutTests
{
    [Fact]
    public void RepositorySection_PlacesListActionsRightOfTheSectionHint()
    {
        var section = GetSettingsSection();
        var hint = Assert.Single(section.Descendants(),
            element => ((string?)element.Attribute("Text"))?.Contains("AppUiKeys.PluginRepositoryHint") == true);

        var actions = Assert.Single(section.Descendants().OfType<XElement>(),
            element => element.Name.LocalName == "StackPanel" &&
                       (string?)element.Attribute("Grid.Column") == "1" &&
                       element.Descendants().Any(child =>
                           (string?)child.Attribute("Command") == "{Binding AddPluginRepositoryCommand}"));
        Assert.Equal("Right", (string?)actions.Attribute("HorizontalAlignment"));
        Assert.Equal(hint.Parent, actions.Parent);

        var button = Assert.Single(actions.Elements());
        Assert.Equal("{Binding AddPluginRepositoryCommand}", (string?)button.Attribute("Command"));
        Assert.Equal("+", (string?)button.Attribute("Content"));
        Assert.Equal("{DynamicResource SkyFontSubtitle}", (string?)button.Attribute("FontSize"));
        Assert.Contains("AppUiKeys.AddPluginRepositoryTooltip", (string?)button.Attribute("ToolTip.Tip"));
    }

    [Fact]
    public void RepositorySection_UsesSharedGridWithInlineUrlAndStatusCells()
    {
        var section = GetSettingsSection();
        XNamespace grids = "clr-namespace:SkyCD.UI.Controls.Grids;assembly=SkyCD.UI.Components";
        var table = Assert.Single(section.Descendants(grids + "SkyGrid"));
        Assert.Equal("{Binding PluginRepositories}", (string?)table.Attribute("ItemsSource"));

        var header = Assert.Single(table.Elements(grids + "SkyGrid.Header"));
        Assert.Contains(header.Descendants(),
            element => ((string?)element.Attribute("Text"))?.Contains("AppUiKeys.PluginRepositoryColumn") == true);
        Assert.Contains(header.Descendants(),
            element => ((string?)element.Attribute("Text"))?.Contains("AppUiKeys.Status") == true);

        var rows = Assert.Single(table.Elements(grids + "SkyGrid.ItemTemplate"));
        var editor = Assert.Single(rows.Descendants(), element => element.Name.LocalName == "TextBox");
        Assert.Equal("{Binding Url, UpdateSourceTrigger=PropertyChanged}", (string?)editor.Attribute("Text"));
        Assert.Equal("grid-editor", (string?)editor.Attribute("Classes"));

        var status = Assert.Single(rows.Descendants(),
            element => element.Name.LocalName == "Border" && (string?)element.Attribute("Grid.Column") == "1"
                && element.Descendants().Any(child => (string?)child.Attribute("Text") == "{Binding StateLabel}"));
        Assert.Contains(status.Descendants(),
            element => (string?)element.Attribute("Text") == "{Binding StateLabel}");
        var badge = Assert.Single(status.Descendants(),
            element => element.Name.LocalName == "Border" && (string?)element.Attribute("IsVisible") == "{Binding IsBuiltIn}");
        Assert.Contains("AppUiKeys.PluginRepositoryBuiltIn", (string?)badge.Descendants()
            .First(child => child.Name.LocalName == "TextBlock").Attribute("Text"));

        var remove = Assert.Single(rows.Descendants(),
            element => element.Name.LocalName == "Button");
        Assert.Contains(".RemovePluginRepositoryCommand", (string?)remove.Attribute("Command"));
        Assert.Equal("{Binding}", (string?)remove.Attribute("CommandParameter"));

        // Issue #2509: the URL error lives in a fixed-size indicator beside the editor, so the row
        // keeps its height instead of growing a second line.
        var indicator = Assert.Single(rows.Descendants(),
            element => element.Name.LocalName == "Border"
                && (string?)element.Attribute("Classes") == "grid-validation-indicator");
        Assert.Equal("{Binding Error, Converter={x:Static avaloniaConverters:StringConverters.IsNotNullOrEmpty}}",
            (string?)indicator.Attribute("IsVisible"));
        Assert.Equal("{Binding Error}", (string?)indicator.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding Error}", (string?)indicator.Attribute("ToolTip.Tip"));
        Assert.DoesNotContain(rows.Descendants(),
            element => (string?)element.Attribute("Text") == "{Binding Error}");
    }

    [Fact]
    public void RepositorySection_KeepsLiteralTypographyAndSpacingOutOfTheMarkup()
    {
        var markup = GetSettingsSection().ToString();

        Assert.DoesNotMatch(new Regex("(FontSize|Spacing|RowSpacing|ColumnSpacing)=\"[0-9.]+\""), markup);
        Assert.DoesNotMatch(new Regex("(Margin|Padding)=\"[0-9.]+\""), markup);
    }

    private static XElement GetSettingsSection()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);
        return Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowPluginsSettingsSection}");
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

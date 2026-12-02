using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.Plugin.Feature.Split.Tests;

/// <summary>
/// Issue #1310: the split form is plugin content embedded in a host-owned window. The host sizes and closes
/// the window; the wizard lays out its settings, navigation and progress inside that window.
/// </summary>
public sealed class SplitEditorLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void SizeAndPatternHintsAndProgressHaveAccessibleDescriptions()
    {
        var root = ReadSplitEditor();
        var size = root.Descendants(Avalonia + "TextBox").Single(item => (string?)item.Attribute("Name") == "SizeInput");
        var pattern = root.Descendants(Avalonia + "TextBox").Single(item => (string?)item.Attribute("Name") == "PatternInput");
        var progress = root.Descendants(Avalonia + "ProgressBar").Single();

        Assert.Contains("PartSizeHint", size.Attribute("AutomationProperties.HelpText")?.Value);
        Assert.Contains("PatternHint", pattern.Attribute("AutomationProperties.HelpText")?.Value);
        Assert.Contains("UiKeys.Progress", progress.Attribute("AutomationProperties.Name")?.Value);
    }

    [Fact]
    public void TheFormIsEmbeddableContentNotAWindow()
    {
        var root = ReadSplitEditor();

        Assert.Equal(Avalonia + "UserControl", root.Name);
        Assert.Null(root.Attribute("Width"));
        Assert.Null(root.Attribute("Height"));
    }

    [Fact]
    public void TheForm_DoesNotDeclareLiteralInsets()
    {
        var xaml = ReadSplitEditor().ToString();

        Assert.DoesNotContain("Margin=\"0,", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Margin=\"8", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Padding=\"0,", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatPicker_ShowsFormatDisplayNames()
    {
        var picker = ReadSplitEditor()
            .Descendants(Avalonia + "ComboBox")
            .Single(box => ((string?)box.Attribute("SelectedItem"))?.Contains("SelectedSplitFormat",
                StringComparison.Ordinal) == true);

        Assert.NotNull(picker.Element(Avalonia + "ComboBox.ItemTemplate"));
        Assert.Contains("DisplayName", picker.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void WizardOffersBackNextSplitAndCancel()
    {
        var buttons = ReadSplitEditor().Descendants(Avalonia + "Button").ToArray();

        var split = Assert.Single(buttons, button =>
            (string?)button.Attribute("Command") == "{Binding SplitCommand}");
        Assert.Equal("True", split.Attribute("IsDefault")?.Value);

        Assert.Single(buttons, button => (string?)button.Attribute("Command") == "{Binding BackCommand}");
        var next = Assert.Single(buttons, button =>
            (string?)button.Attribute("Command") == "{Binding NextCommand}");
        Assert.Equal("True", next.Attribute("IsDefault")?.Value);
        var cancel = Assert.Single(buttons, button =>
            (string?)button.Attribute("IsCancel") == "True");
        Assert.Equal("OnCancelClicked", cancel.Attribute("Click")?.Value);
    }

    [Fact]
    public void WizardShowsEntryCountWithoutSourceCatalogLabels()
    {
        var xaml = ReadSplitEditor().ToString();
        Assert.Contains("{Binding EntrySummary}", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SourceCatalog", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("{Binding SourceName}", xaml, StringComparison.Ordinal);
    }

    private static XElement ReadSplitEditor()
    {
        var path = Path.Combine(FindRepoRoot(), "Plugins", "SkyCD.Plugin.Feature.Split", "Views",
            "SplitEditor.axaml");
        return XElement.Load(path);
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

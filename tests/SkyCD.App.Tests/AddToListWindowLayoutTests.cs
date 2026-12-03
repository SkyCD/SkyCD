using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

public class AddToListWindowLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace IconPacks = "https://github.com/MahApps/IconPacks.Avalonia";
    private static readonly XNamespace Xaml2006 = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void ContentColumn_ScrollsAllFieldsAbovePinnedActions()
    {
        var column = GetContentColumn();
        var viewer = GetSourceRegion(column);
        var form = Assert.Single(viewer.Elements(Avalonia + "Grid"));
        var nameBlock = GetNameBlock(column);
        var sourceDetails = Assert.Single(form.Elements(Avalonia + "Grid"));
        var targetPlacement = GetTargetPlacement(column);
        var actions = Assert.Single(column.Elements(Avalonia + "StackPanel"));

        Assert.Equal("*,Auto", (string?)column.Attribute("RowDefinitions"));
        Assert.Equal("Auto,Auto,Auto", (string?)form.Attribute("RowDefinitions"));
        Assert.Equal("0", (string?)nameBlock.Attribute("Grid.Row") ?? "0");
        Assert.Equal("1", (string?)sourceDetails.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)targetPlacement.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)actions.Attribute("Grid.Row"));
        Assert.Contains(actions.Elements(Avalonia + "Button"),
            button => (string?)button.Attribute("Command") == "{Binding ConfirmCommand}");
    }

    [Fact]
    public void DestinationRadios_RenderDirectlyWithoutATabStrip()
    {
        var column = GetContentColumn();
        var destinationSection = GetTargetPlacement(column);

        Assert.DoesNotContain(column.Descendants(Avalonia + "TabControl"), _ => true);
        Assert.DoesNotContain(column.Descendants(Avalonia + "TabItem"), _ => true);
        Assert.DoesNotContain(column.Elements(Avalonia + "Grid"),
            grid => (string?)grid.Attribute(Xaml2006 + "Name") == "SourceTabHost");

        var radios = destinationSection.Descendants(Avalonia + "RadioButton").ToList();
        Assert.Equal(2, radios.Count);
        Assert.Contains(radios, radio => (string?)radio.Attribute("CommandParameter") == "NewMedia");
        Assert.Contains(radios, radio => (string?)radio.Attribute("CommandParameter") == "SelectedFolder");
    }

    [Fact]
    public void DestinationSection_StartsWithSeparatorBeforeHintAndChoices()
    {
        var destinationSection = GetTargetPlacement(GetContentColumn());
        var children = destinationSection.Elements().ToList();

        Assert.Equal("{Binding IsDestinationSectionVisible}", (string?)destinationSection.Attribute("IsVisible"));
        Assert.Equal(Avalonia + "Border", children[0].Name);
        Assert.Equal("DestinationSeparator", (string?)children[0].Attribute(Xaml2006 + "Name"));
        Assert.Equal(Avalonia + "TextBlock", children[1].Name);
        Assert.Equal("{Binding IsSourceTitleOnly}", (string?)children[1].Attribute("IsVisible"));
        Assert.Contains("TitleOnlyMediaHint", (string?)children[1].Attribute("Text"));
        Assert.All(children.Skip(2), child => Assert.Equal(Avalonia + "RadioButton", child.Name));
    }

    [Fact]
    public void AccountConnectorRow_LeavesTheSharedDestinationDividerAsTheOnlyBottomLine()
    {
        var connectors = Assert.Single(GetContentColumn().Descendants(Avalonia + "ItemsControl"),
            control => (string?)control.Attribute("ItemsSource") == "{Binding VisibleAccountConnectors}");
        var row = Assert.Single(connectors.Descendants(Avalonia + "Border"));

        Assert.Null(row.Attribute("BorderThickness"));
    }

    [Fact]
    public void DestinationDescription_IsPartOfTheSelectedFolderOption()
    {
        // Issue #1314: the destination used to float as a dim line under both radios. It now renders
        // as the selected-folder option's own second line, so it lives and hides with that option.
        var group = GetTargetPlacement(GetContentColumn());

        var caption = Assert.Single(group.Descendants(Avalonia + "TextBlock"),
            textBlock => (string?)textBlock.Attribute(Xaml2006 + "Name") == "TargetParentDescriptionText");
        var owner = Assert.Single(caption.Ancestors(Avalonia + "RadioButton"));
        Assert.Equal("SelectedFolder", (string?)owner.Attribute("CommandParameter"));
        Assert.Equal("{Binding HasTargetParentDescription}", (string?)caption.Attribute("IsVisible"));
        Assert.Equal("{Binding TargetParentDescription}", (string?)caption.Attribute("Text"));

        // No detached description sits between the options and the action row.
        Assert.DoesNotContain(group.Elements(Avalonia + "TextBlock"),
            textBlock => (string?)textBlock.Attribute("Text") == "{Binding TargetParentDescription}");
    }

    [Fact]
    public void SourcePanel_FillsTheStarRowAndScrollsVertically()
    {
        var column = GetContentColumn();
        var viewer = GetSourceRegion(column);

        Assert.Equal("ScrollViewer", viewer.Name.LocalName);
        Assert.Equal("0", (string?)viewer.Attribute("Grid.Row") ?? "0");
        Assert.Null(viewer.Attribute("MaxHeight"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        // Every source-specific tab keeps its own layout inside the scrolling region.
        var form = Assert.Single(viewer.Elements(Avalonia + "Grid"));
        var details = Assert.Single(form.Elements(Avalonia + "Grid"));
        Assert.Equal("Top", (string?)details.Attribute("VerticalAlignment"));

        foreach (var source in new[]
                 {
                     "{Binding IsSourceMedia}",
                     "{Binding IsSourceFolder}",
                     "{Binding IsInternetSourceSection}"
                 })
        {
            Assert.Contains(details.Elements(),
                element => (string?)element.Attribute("IsVisible") == source);
        }

        Assert.Contains(viewer.Descendants(Avalonia + "ComboBox"),
            comboBox => comboBox.Attribute("SelectedItem")?.Value == "{Binding SelectedLocation}");
    }

    [Fact]
    public void ValidationMessages_RenderInlineBesideTheirFields()
    {
        // Issue #1313: errors moved from a shared window footer to the field that causes them.
        var root = GetRootGrid();
        var contentColumn = Assert.Single(root.Elements(Avalonia + "Grid"),
            grid => (string?)grid.Attribute(Xaml2006 + "Name") == "ContentColumn");
        var nameBlock = GetNameBlock(contentColumn);
        var sourceRegion = Assert.Single(contentColumn.Elements(Avalonia + "ScrollViewer"));

        Assert.Null(root.Attribute("RowDefinitions"));
        Assert.DoesNotContain(root.Elements(), element => element.Name == Avalonia + "TextBlock");
        Assert.DoesNotContain(root.Descendants(Avalonia + "TextBlock"),
            textBlock => (string?)textBlock.Attribute(Xaml2006 + "Name") == "ValidationMessageText");

        var connectionForm = XDocument.Parse(ReadRepoFile(
            "src", "SkyCD.Presentation", "Views", "RemoteConnectionForm.axaml")).Root!;

        var fieldHosts = new (XElement Host, string Binding)[]
        {
            (nameBlock, "MediaNameValidationMessage"),
            (sourceRegion, "DriveValidationMessage"),
            (sourceRegion, "FolderPathValidationMessage"),
            (connectionForm, "InternetAddressValidationMessage"),
            (connectionForm, "InternetPortValidationMessage"),
            (connectionForm, "InternetPathValidationMessage"),
            (connectionForm, "InternetCredentialsValidationMessage"),
            (sourceRegion, "AccountValidationMessage"),
            (sourceRegion, "CaptureTypeValidationMessage"),
            (sourceRegion, "CaptureLocationValidationMessage"),
            (sourceRegion, "CaptureDestinationValidationMessage"),
        };

        foreach (var (host, binding) in fieldHosts)
        {
            Assert.Contains(host.Descendants(Avalonia + "TextBlock"),
                textBlock => (string?)textBlock.Attribute("Text") == $"{{Binding {binding}}}");
        }

        var errorBlocks = root.Descendants(Avalonia + "TextBlock")
            .Concat(connectionForm.Descendants(Avalonia + "TextBlock"))
            .Where(textBlock => ((string?)textBlock.Attribute("Text"))
                ?.EndsWith("ValidationMessage}", StringComparison.Ordinal) == true)
            .ToList();
        Assert.True(errorBlocks.Count >= fieldHosts.Length,
            "every failing field needs its own inline message block.");
        Assert.All(errorBlocks, textBlock =>
        {
            Assert.Equal("validation-message", (string?)textBlock.Attribute("Classes"));
            Assert.Null(textBlock.Attribute("IsVisible"));
        });

        // The visible text is announced through the focusable field as well.
        Assert.Contains(nameBlock.Descendants(Avalonia + "TextBox"),
            textBox => (string?)textBox.Attribute("AutomationProperties.HelpText")
                == "{Binding MediaNameValidationMessage}");
        Assert.Contains(connectionForm.Descendants(Avalonia + "TextBox"),
            textBox => (string?)textBox.Attribute("AutomationProperties.HelpText")
                == "{Binding InternetAddressValidationMessage}");
    }

    [Fact]
    public void SourceSelector_UsesDistinctColoredArtwork()
    {
        // Issue #1099: every source mode shows its own colored artwork from the shared Twemoji pipeline,
        // instead of the monochrome line glyphs introduced with #1061.
        var document = XDocument.Parse(ReadRepoFile("src", "SkyCD.App", "Views", "AddToListWindow.axaml"));
        var buttons = document.Descendants(Avalonia + "Button")
            .Where(button => ((string?)button.Attribute("Classes") ?? string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains("source"))
            .ToList();

        Assert.Equal(5, buttons.Count);
        Assert.DoesNotContain(document.Descendants(IconPacks + "PackIconControl"),
            icon => icon.Ancestors(Avalonia + "Button")
                .Any(button => ((string?)button.Attribute("Classes") ?? string.Empty).Contains("source")));

        var images = buttons
            .Select(button => Assert.Single(button.Descendants(Avalonia + "Image")))
            .ToList();
        var sources = images.Select(image => (string?)image.Attribute("Source")).ToList();

        Assert.Equal(
            ["{x:Static icons:SourceIcons.Media}",
             "{x:Static icons:SourceIcons.Folder}",
             "{x:Static icons:SourceIcons.Internet}",
             "{x:Static icons:SourceIcons.TitleOnly}",
             "{x:Static icons:SourceIcons.Capture}"],
            sources);
        Assert.All(images, image =>
        {
            Assert.Equal("40", (string?)image.Attribute("Width"));
            Assert.Equal("40", (string?)image.Attribute("Height"));
        });
    }

    [Fact]
    public void Layout_UsesDesignTokensForSpacing()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "AddToListWindow.axaml");

        foreach (var token in new[]
                 {
                     "{DynamicResource SkySpaceXs}",
                     "{DynamicResource SkySpaceSm}",
                     "{DynamicResource SkyInsetXxs}",
                     "{DynamicResource SkyWindowPadding}"
                 })
        {
            Assert.Contains(token, xaml, StringComparison.Ordinal);
        }
    }

    private static XElement GetContentColumn() => Assert.Single(GetRootGrid().Elements(Avalonia + "Grid"),
        grid => (string?)grid.Attribute(Xaml2006 + "Name") == "ContentColumn");

    private static XElement GetTargetPlacement(XElement column) =>
        Assert.Single(GetSourceRegion(column).Elements(Avalonia + "Grid").Elements(Avalonia + "StackPanel"),
            panel => (string?)panel.Attribute(Xaml2006 + "Name") == "TargetPlacementGroup");

    private static XElement GetNameBlock(XElement column) =>
        Assert.Single(GetSourceRegion(column).Elements(Avalonia + "Grid").Elements(Avalonia + "StackPanel"),
            panel => (string?)panel.Attribute(Xaml2006 + "Name") == "NameLocationBlock");

    private static XElement GetSourceRegion(XElement column) =>
        Assert.Single(column.Elements(Avalonia + "ScrollViewer"));

    private static XElement GetRootGrid()
    {
        var document = XDocument.Parse(ReadRepoFile("src", "SkyCD.App", "Views", "AddToListWindow.axaml"));
        return Assert.Single(document.Root!.Elements(Avalonia + "Grid"));
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var fullPath = Path.Combine([FindRepoRoot(), .. parts]);
        return File.ReadAllText(fullPath);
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

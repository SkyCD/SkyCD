using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.App.Tests;

public class OptionsWindowLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Grids = "clr-namespace:SkyCD.UI.Controls.Grids;assembly=SkyCD.UI.Components";
    private static readonly XNamespace Xaml2006 = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Sidebar_WrapsLongCategoryNames()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);

        var sidebarItem = Assert.Single(document.Descendants(Avalonia + "TextBlock"),
            element => element.Attribute("Classes.sidebarGroup") is not null);
        Assert.Equal("Wrap", (string?)sidebarItem.Attribute("TextWrapping"));
    }

    [Theory]
    [InlineData("StatusVariants", "statusVariantRepository")]
    [InlineData("ScanExclusionRules", "scanExclusionRuleRepository")]
    [InlineData("AiScanExclusions", "aiScanExclusionRepository")]
    public void ConfirmedResetLoadsTheDraftAndPersistsOnlyOnOptionsAcceptance(string section, string repository)
    {
        var source = ReadRepoFile("src", "SkyCD.App", "Views", "MainWindow.Options.cs");
        var reset = source.IndexOf($"private async Task Reset{section}RequestedAsync(", StringComparison.Ordinal);
        Assert.True(reset >= 0);
        var end = source.IndexOf("\n    }", reset, StringComparison.Ordinal);
        Assert.True(end > reset);
        var resetHandler = source[reset..end];
        Assert.Contains($"dialogVm.Set{section}({repository}.CreateDefaultEntries()", resetHandler, StringComparison.Ordinal);
        Assert.DoesNotContain("ReplaceAll", resetHandler, StringComparison.Ordinal);

        var persistCall = $"{repository}.ReplaceAll(e.Dialog.Get{section}());";
        var accepted = source.IndexOf("if (accepted == true)", StringComparison.Ordinal);
        var persist = source.IndexOf(persistCall, StringComparison.Ordinal);
        Assert.True(accepted >= 0);
        var rejected = source.IndexOf("\n            else", accepted, StringComparison.Ordinal);
        Assert.True(persist > accepted && persist < rejected);
        Assert.Equal(persist, source.LastIndexOf($"{repository}.ReplaceAll(", StringComparison.Ordinal));
    }

    [Fact]
    public void OptionsWindow_OmitsTheSharedBreadcrumb()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");

        Assert.DoesNotContain("CurrentCategoryPath", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomPropertiesSection_UsesFullHeightStatusesGridLayout()
    {
        var section = GetCustomPropertiesSection();

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("Auto,*,Auto", (string?)section.Attribute("RowDefinitions"));
        Assert.Equal("{DynamicResource SkySpaceSm}", (string?)section.Attribute("RowSpacing"));
    }

    [Fact]
    public void CustomPropertiesSection_StartsWithDescriptionAndRightAlignedToolbar()
    {
        // Issue #1213: the page title duplicated the breadcrumb, so the section now
        // starts with the description row and only the table keeps a divider.
        var section = GetCustomPropertiesSection();
        var toolbar = Assert.Single(section.Descendants(Avalonia + "StackPanel"),
            panel => (string?)panel.Attribute("HorizontalAlignment") == "Right");
        var buttons = toolbar.Elements(Avalonia + "Button").ToArray();

        Assert.Single(buttons);
        Assert.All(buttons, button =>
        {
            Assert.Equal("icon-action", (string?)button.Attribute("Classes"));
            Assert.Equal("28", (string?)button.Attribute("Height"));
            Assert.Equal("{DynamicResource SkyFontSubtitle}", (string?)button.Attribute("FontSize"));
        });
        Assert.Contains("AddCustomPropertyCommand", buttons[0].ToString(), StringComparison.Ordinal);
        AssertRowAction(section, "RemoveCustomPropertyCommand");
        Assert.DoesNotContain(section.Elements(Avalonia + "Border"),
            border => (string?)border.Attribute("Height") == "1" && (string?)border.Attribute("Background") == "{DynamicResource ThemeBorderLowBrush}");
    }

    [Fact]
    public void CustomPropertiesSection_UsesSharedGridWithTwoInlineEditors()
    {
        var section = GetCustomPropertiesSection();
        var table = Assert.Single(section.Elements(Grids + "SkyGrid"));
        Assert.Equal("1", (string?)table.Attribute("Grid.Row"));
        Assert.Null(table.Attribute("MaxHeight"));
        Assert.Equal("{Binding CustomProperties}", (string?)table.Attribute("ItemsSource"));

        var header = Assert.Single(table.Elements(Grids + "SkyGrid.Header"));
        var headings = header.Descendants(Avalonia + "TextBlock").ToArray();
        Assert.Equal(2, headings.Length);
        Assert.Contains(headings, text => text.ToString().Contains("AppUiKeys.PropertyName", StringComparison.Ordinal));
        Assert.Contains(headings, text => text.ToString().Contains("AppUiKeys.DefaultValue", StringComparison.Ordinal));

        var template = Assert.Single(table.Descendants(Avalonia + "DataTemplate"));
        var textBoxes = template.Descendants(Avalonia + "TextBox").ToArray();
        Assert.Equal(2, textBoxes.Length);
        Assert.Contains("Binding Name", textBoxes[0].ToString(), StringComparison.Ordinal);
        Assert.Contains("Binding DefaultValue", textBoxes[1].ToString(), StringComparison.Ordinal);
        Assert.All(textBoxes, textBox =>
        {
            Assert.Equal("grid-editor", (string?)textBox.Attribute("Classes"));
            Assert.Contains("Mode=TwoWay", textBox.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void CustomPropertiesSection_UsesAnInlineIndicatorForNameErrors()
    {
        var section = GetCustomPropertiesSection();
        AssertGridValidationIndicator(section, "NameValidationMessage");
    }

    [Fact]
    public void StatusesSection_UsesAnInlineIndicatorForIconErrors()
    {
        var section = GetSection("ShowStatusesSection");
        AssertGridValidationIndicator(section, "IconGlyphValidationMessage");
    }

    [Fact]
    public void RequiredFieldsSection_UsesInlineIndicatorsForBothEditors()
    {
        var section = GetSection("ShowRequiredFieldsSection");
        AssertGridValidationIndicator(section, "FileTypeValidationMessage");
        AssertGridValidationIndicator(section, "FieldNamesValidationMessage");
    }

    /// <summary>
    /// Issue #2509: editable grid rows carry the message in a fixed-size indicator instead of a
    /// callout row, so showing an error never resizes the row or shifts its neighbours.
    /// </summary>
    private static void AssertGridValidationIndicator(XElement host, string binding)
    {
        var indicator = Assert.Single(host.Descendants(Avalonia + "Border"),
            border => (string?)border.Attribute("Classes") == "grid-validation-indicator"
                && (string?)border.Attribute("AutomationProperties.Name") == $"{{Binding {binding}}}");
        Assert.Contains($"Binding {binding},", (string?)indicator.Attribute("IsVisible"));
        Assert.Equal($"{{Binding {binding}}}", (string?)indicator.Attribute("ToolTip.Tip"));

        var editor = Assert.Single(indicator.Parent!.Elements(),
            element => element.Name.LocalName != "Border");
        Assert.Equal($"{{Binding {binding}}}", (string?)editor.Attribute("AutomationProperties.HelpText"));
        Assert.Equal((string?)indicator.Attribute("IsVisible"), (string?)editor.Attribute("Classes.invalid"));
    }

    private static XElement GetCustomPropertiesSection()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);

        return Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowCustomPropertiesSection}");
    }

    [Fact]
    public void ToolbarSection_HostsTheToolbarCustomizationControls()
    {
        var section = GetToolbarSection();
        Assert.Equal("Auto,*", (string?)section.Attribute("RowDefinitions"));
        Assert.Contains("AppUiKeys.CustomizeToolbarHint", section.ToString(), StringComparison.Ordinal);

        var commands = section.Descendants(Avalonia + "Button")
            .Select(button => button.Attribute("Command")?.Value ?? string.Empty)
            .ToArray();
        Assert.Equal(
        [
            "{Binding Toolbar.AddCommand}",
            "{Binding Toolbar.RemoveCommand}",
            "{Binding Toolbar.AddSeparatorCommand}",
            "{Binding Toolbar.MoveUpCommand}",
            "{Binding Toolbar.MoveDownCommand}",
            "{Binding Toolbar.ResetCommand}"
        ], commands);
        Assert.Contains("Toolbar.AvailableCommands", section.ToString(), StringComparison.Ordinal);
        Assert.Contains("Toolbar.SelectedItems", section.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MoveUp", "MoveDetailsColumnUpCommand", "Toolbar.MoveUpCommand")]
    [InlineData("MoveDown", "MoveDetailsColumnDownCommand", "Toolbar.MoveDownCommand")]
    public void DetailsColumnsAndToolbar_UseTheSameLocalizedReorderLabels(
        string labelKey, string detailsCommand, string toolbarCommand)
    {
        var detailsButton = AssertRowAction(GetSection("ShowDetailsColumnsSection"), detailsCommand);
        var toolbarButton = Assert.Single(GetToolbarSection().Descendants(Avalonia + "Button"),
            button => (string?)button.Attribute("Command") == "{Binding " + toolbarCommand + "}");

        var expected = "{i18n:Translate {x:Static appLoc:AppUiKeys." + labelKey + "}}";
        Assert.Equal(expected, (string?)detailsButton.Attribute("ToolTip.Tip"));
        Assert.Equal(expected, (string?)detailsButton.Attribute("AutomationProperties.Name"));
        Assert.Equal(expected, (string?)toolbarButton.Attribute("ToolTip.Tip"));
        Assert.Equal(expected, (string?)toolbarButton.Attribute("AutomationProperties.Name"));
    }

    private static XElement AssertRowAction(XElement section, string command)
    {
        var button = Assert.Single(section.Descendants(Avalonia + "Button"),
            candidate => ((string?)candidate.Attribute("Command"))?.EndsWith($".{command}}}", StringComparison.Ordinal) == true);
        Assert.Contains(button.Ancestors(), element => element.Name == Avalonia + "DataTemplate");
        Assert.Equal("{Binding}", (string?)button.Attribute("CommandParameter"));
        return button;
    }

    [Fact]
    public void ToolbarSection_ShowsACommandIconInBothLists()
    {
        // Issue #933: commands are recognizable before they are added, so both lists carry the icon column.
        var section = GetToolbarSection();
        var lists = section.Descendants(Avalonia + "ListBox").ToArray();
        Assert.Equal(2, lists.Length);

        foreach (var list in lists)
        {
            var template = Assert.Single(list.Descendants(Avalonia + "DataTemplate"));
            var icon = Assert.Single(template.Descendants(Avalonia + "Image"));
            Assert.Contains("IconPath", (string?)icon.Attribute("Source"), StringComparison.Ordinal);
            Assert.Contains("ToolbarIconConverter", (string?)icon.Attribute("Source"), StringComparison.Ordinal);
            Assert.Equal("{DynamicResource SkyIconSize}", (string?)icon.Attribute("Width"));
            Assert.Equal("{DynamicResource SkyIconSize}", (string?)icon.Attribute("Height"));

            // The icon owns the first column; the label (or the separator line) sits beside it in the second.
            var row = Assert.IsType<XElement>(icon.Parent);
            Assert.Equal("Grid", row.Name.LocalName);
            Assert.Equal("Auto,*", (string?)row.Attribute("ColumnDefinitions"));
            Assert.Null(icon.Attribute("Grid.Column"));
            string ColumnOf(XElement element) => element.AncestorsAndSelf()
                .Select(node => (string?)node.Attribute("Grid.Column"))
                .First(column => column is not null)!;
            var label = row.Descendants().First(element => (string?)element.Attribute("Text") == "{Binding Label}");
            var separatorLine = row.Descendants()
                .Where(element => (string?)element.Attribute("IsVisible") == "{Binding IsSeparator}")
                .ToArray();
            Assert.Equal("1", ColumnOf(label));

            // The separator line spans the icon and label columns.
            Assert.All(separatorLine, element =>
            {
                Assert.Equal("0", ColumnOf(element));
                Assert.Equal("2", (string?)element.Attribute("Grid.ColumnSpan"));
            });
        }

        // The commands list shows the category under the label; the toolbar list keeps the plain separator line.
        Assert.Contains(lists[0].Descendants(Avalonia + "TextBlock"), text => (string?)text.Attribute("Text") == "{Binding Category}");
        Assert.Contains(lists[1].Descendants(Avalonia + "Border"), border => (string?)border.Attribute("Height") == "1");
    }

    [Fact]
    public void ToolbarCategory_ShipsForEverySupportedCulture()
    {
        foreach (var culture in new[] { "en", "lt" })
        {
            var yaml = ReadRepoFile("src", "SkyCD.Presentation", "Translations", $"{culture}-UI.yaml");

            Assert.Contains("toolbars:", yaml, StringComparison.Ordinal);
        }
    }

    private static XElement GetToolbarSection()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);

        return Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowToolbarSection}");
    }

    [Fact]
    public void AiDescriptionSection_UsesFullHeightGridWithStarSizedMimeList()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);
        var section = Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowAiDescriptionSection}");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("Auto,Auto,*,Auto", (string?)section.Attribute("RowDefinitions"));
        Assert.Null(section.Attribute("Height"));

        var list = Assert.Single(section.Descendants(Grids + "SkyGrid"),
            grid => (string?)grid.Attribute("ItemsSource") == "{Binding AiScanExclusions}");
        Assert.Null(list.Attribute("Height"));

        var listHost = list.Parent!;
        Assert.Equal("Grid", listHost.Name.LocalName);
        Assert.Equal("Auto,*", (string?)listHost.Attribute("RowDefinitions"));
        Assert.Equal("2", (string?)listHost.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)list.Attribute("Grid.Row"));
        AssertRowAction(section, "RemoveAiScanExclusionCommand");

        // The divider stays above the MIME group.
        var divider = Assert.Single(section.Elements(Avalonia + "Border"),
            border => (string?)border.Attribute("Grid.Row") == "1");
        Assert.Equal("1", (string?)divider.Attribute("Height"));
        AssertGridValidationIndicator(list, "MimeTypeValidationMessage");
    }

    [Fact]
    public void ScanSection_HostsSettingsInItsOwnScrollablePage()
    {
        var section = GetScanSection();

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("*", (string?)section.Attribute("RowDefinitions"));

        var viewer = Assert.Single(section.Elements(Avalonia + "ScrollViewer"));
        Assert.Null(viewer.Attribute("Grid.Row"));
        Assert.Equal("ScanSettingsScrollViewer", (string?)viewer.Attribute(Xaml2006 + "Name"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        var settings = Assert.Single(viewer.Elements(Avalonia + "StackPanel"));
        var settingsMarkup = settings.ToString();
        Assert.Contains("AppUiKeys.ScanSettings", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.IncludeExtendedInfo", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.IncludeMetadata", settingsMarkup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ShowScanErrorsAfterScan", settingsMarkup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SaveScanErrorsToComments", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.SkipSymbolicLinks", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.HiddenSystemEntries", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("UiKeys.ScanCompletionHeader", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.EjectMediaAfterScan", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.ActivateMainWindowAfterScan", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.PlaySoundAfterScan", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("ResetScanExclusionRulesCommand", settingsMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanConcurrency", settingsMarkup, StringComparison.Ordinal);

        Assert.DoesNotContain(section.Elements(Avalonia + "StackPanel"),
            panel => panel.ToString().Contains("AppUiKeys.ScanSettings", StringComparison.Ordinal));
    }

    [Fact]
    public void ScanExclusionsSection_HostsOnlyTheAttributeSkips()
    {
        var section = GetSection("ShowScanExclusionsSection");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("*", (string?)section.Attribute("RowDefinitions"));

        var viewer = Assert.Single(section.Elements(Avalonia + "ScrollViewer"));
        Assert.Equal("ScanExclusionsScrollViewer", (string?)viewer.Attribute(Xaml2006 + "Name"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        var form = Assert.Single(viewer.Elements(Avalonia + "StackPanel"));
        var markup = form.ToString();
        Assert.Contains("AppUiKeys.ExclusionByAttributes", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SkipSymbolicLinks", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.HiddenSystemEntries", markup, StringComparison.Ordinal);
        var policy = Assert.Single(form.Descendants(XName.Get("LabeledSelect", "using:SkyCD.UI.Controls.Inputs")));
        Assert.Equal("True", (string?)policy.Attribute("Clearable"));
        Assert.Equal("{Binding SelectedHiddenSystemPolicyIndex}", (string?)policy.Attribute("SelectedIndex"));
        Assert.Contains("AppUiKeys.HiddenSystemPolicyPlaceholder", (string?)policy.Attribute("PlaceholderText"), StringComparison.Ordinal);
        Assert.DoesNotContain("UiKeys.HiddenSystemPolicyInclude", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SkipRecycleBins", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SkipWellKnownSystemFolders", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SkipEmptyFolders", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.SkipOnlineOnlyCloudFiles", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanExclusionRules", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("IncludeExtendedInfo", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowScanErrorsAfterScan", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveScanErrorsToComments", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanConcurrency", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ScanPerformanceSection_HostsOnlyTheWorkerAndCpuControls()
    {
        var section = GetSection("ShowScanPerformanceSection");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("*", (string?)section.Attribute("RowDefinitions"));

        var viewer = Assert.Single(section.Elements(Avalonia + "ScrollViewer"));
        Assert.Equal("ScanPerformanceScrollViewer", (string?)viewer.Attribute(Xaml2006 + "Name"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        var stack = Assert.Single(viewer.Elements(Avalonia + "StackPanel"));
        var markup = stack.ToString();
        Assert.Contains("AppUiKeys.ScanConcurrencyMode", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ScanConcurrencyManualWorkers", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ScanConcurrencyCpuShare", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ScanConcurrencyLoadShrink", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ScanConcurrencyLoadSuspend", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ScanConcurrencyHint", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.SkipSymbolicLinks", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowScanErrorsAfterScan", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ResetScanExclusionRulesCommand", markup, StringComparison.Ordinal);
        Assert.Equal(5, stack.Elements().Count(element => element.Name.LocalName == "Grid"));
    }

    [Fact]
    public void ScanRulesSection_HostsOnlyThePatternTableAndToolbar()
    {
        var section = GetSection("ShowScanRulesSection");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("Auto,*,Auto", (string?)section.Attribute("RowDefinitions"));

        var toolbar = Assert.Single(section.Elements(Avalonia + "Grid"),
            grid => grid.Attribute("Grid.Row") is null);
        var toolbarMarkup = toolbar.ToString();
        Assert.Contains("AppUiKeys.ExclusionRules", toolbarMarkup, StringComparison.Ordinal);
        Assert.Contains("ResetScanExclusionRulesCommand", toolbarMarkup, StringComparison.Ordinal);
        Assert.Contains("AddScanExclusionRuleCommand", toolbarMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveScanExclusionRuleCommand", toolbarMarkup, StringComparison.Ordinal);
        AssertRowAction(section, "RemoveScanExclusionRuleCommand");
        Assert.DoesNotContain("AppUiKeys.SkipSymbolicLinks", section.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("UiKeys.ScanCompletionHeader", section.ToString(), StringComparison.Ordinal);

        var rules = Assert.Single(section.Elements(Grids + "SkyGrid"));
        Assert.Equal("1", (string?)rules.Attribute("Grid.Row"));
        Assert.Equal("ScanExclusionRulesList", (string?)rules.Attribute(Xaml2006 + "Name"));
        Assert.Equal("{Binding ScanExclusionRules}", (string?)rules.Attribute("ItemsSource"));

        AssertGridValidationIndicator(rules, "PatternValidationMessage");
    }

    [Fact]
    public void ScanCompletionSection_HostsOnlyTheFinishActions()
    {
        var section = GetSection("ShowScanCompletionSection");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("*", (string?)section.Attribute("RowDefinitions"));

        var viewer = Assert.Single(section.Elements(Avalonia + "ScrollViewer"));
        Assert.Equal("ScanCompletionScrollViewer", (string?)viewer.Attribute(Xaml2006 + "Name"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        var markup = Assert.Single(viewer.Elements(Avalonia + "StackPanel")).ToString();
        Assert.DoesNotContain("UiKeys.ScanCompletionHeader", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.EjectMediaAfterScan", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.ActivateMainWindowAfterScan", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.PlaySoundAfterScan", markup, StringComparison.Ordinal);
        Assert.Contains("MediaEjectionSupportHint", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.SkipSymbolicLinks", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ResetScanExclusionRulesCommand", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanExclusionRules", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ScanNewItemSection_HostsOnlyTheMetadataToggle()
    {
        var section = GetSection("ShowScanNewItemSection");

        Assert.Equal("Grid", section.Name.LocalName);
        Assert.Equal("*", (string?)section.Attribute("RowDefinitions"));
        Assert.Equal("options:scan-new-item", (string?)section.Attribute("Tag"));

        var viewer = Assert.Single(section.Elements(Avalonia + "ScrollViewer"));
        Assert.Equal("ScanNewItemScrollViewer", (string?)viewer.Attribute(Xaml2006 + "Name"));
        Assert.Equal("Auto", (string?)viewer.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewer.Attribute("HorizontalScrollBarVisibility"));

        var markup = Assert.Single(viewer.Elements(Avalonia + "StackPanel")).ToString();
        Assert.DoesNotContain("AppUiKeys.ScanNewItemPage", markup, StringComparison.Ordinal);
        Assert.Contains("AppUiKeys.IncludeMetadata", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.IncludeExtendedInfo", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.ShowScanErrorsAfterScan", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.SkipSymbolicLinks", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AppUiKeys.EjectMediaAfterScan", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ResetScanExclusionRulesCommand", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanExclusionRules", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void CollectionsSection_UsesSharedListLayoutWithTwoListsAndToolbarActions()
    {
        var document = XDocument.Parse(ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml"));
        var section = Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowCollectionsSection}");

        Assert.Equal("Auto,*,Auto", (string?)section.Attribute("RowDefinitions"));
        Assert.DoesNotContain("#", section.ToString(), StringComparison.Ordinal);

        var collections = Assert.Single(section.Descendants(Grids + "SkyGrid"));
        Assert.Equal("{Binding CollectionsPage.Collections}", (string?)collections.Attribute("ItemsSource"));
        var members = Assert.Single(section.Descendants(Avalonia + "ListBox"));
        Assert.Equal("{Binding CollectionsPage.FilteredMembers}", (string?)members.Attribute("ItemsSource"));
        Assert.Equal("OnCollectionMemberDoubleTapped", (string?)members.Attribute("DoubleTapped"));

        var commands = section.Descendants(Avalonia + "Button")
            .Select(button => button.Attribute("Command")?.Value ?? string.Empty)
            .ToArray();
        Assert.Equal(
        [
            "{Binding CollectionsPage.AddCollectionCommand}",
            "{Binding CollectionsPage.ConfirmDeleteCollectionCommand}",
            "{Binding CollectionsPage.CancelDeleteCollectionCommand}",
            "{Binding CollectionsPage.ConfirmRemoveMissingEntriesCommand}",
            "{Binding CollectionsPage.CancelRemoveMissingEntriesCommand}",
            "{Binding $parent[Window].((vm:OptionsDialogViewModel)DataContext).CollectionsPage.BeginRenameCollectionCommand}",
            "{Binding $parent[Window].((vm:OptionsDialogViewModel)DataContext).CollectionsPage.CommitRenameCollectionCommand}",
            "{Binding $parent[Window].((vm:OptionsDialogViewModel)DataContext).CollectionsPage.CancelRenameCollectionCommand}",
            "{Binding $parent[Window].((vm:OptionsDialogViewModel)DataContext).CollectionsPage.DeleteCollectionCommand}",
            "",
            "{Binding CollectionsPage.AddSelectedEntriesCommand}",
            "{Binding $parent[Window].((vm:OptionsDialogViewModel)DataContext).CollectionsPage.RequestRemoveSelectedMemberCommand}",
            "{Binding CollectionsPage.ConfirmRemoveSelectedMemberCommand}",
            "{Binding CollectionsPage.CancelRemoveMemberCommand}"
        ], commands);

        var glyphs = section.Descendants(Avalonia + "Button")
            .Where(button => (string?)button.Attribute("Content") is "+" or "-")
            .ToArray();
        Assert.Equal(2, glyphs.Length);
        Assert.All(glyphs, glyph =>
        {
            Assert.Equal("icon-action", (string?)glyph.Attribute("Classes"));
            Assert.Equal("28", (string?)glyph.Attribute("Height"));
            Assert.NotNull(glyph.Attribute("ToolTip.Tip"));
        });

        var menuCommands = section.Descendants(Avalonia + "MenuItem")
            .Select(item => item.Attribute("Command")?.Value ?? string.Empty)
            .ToArray();
        Assert.Equal(
        [
            "{Binding CollectionsPage.RequestRemoveMissingEntriesCommand}",
            "{Binding CollectionsPage.NavigateToSelectedCommand}",
            "{Binding CollectionsPage.OpenMemberFolderCommand}"
        ], menuCommands);
        Assert.All(section.Descendants(Avalonia + "MenuItem"),
            item => Assert.NotNull(item.Attribute("Header")));
        Assert.Single(section.Descendants(Avalonia + "TextBox"));
        Assert.DoesNotContain("NewCollectionNameBox", section.ToString(), StringComparison.Ordinal);
        var memberFilter = Assert.Single(section.Descendants(),
            element => element.Name.LocalName == "SearchTextBox");
        Assert.Equal("{Binding CollectionsPage.MemberFilterText}", (string?)memberFilter.Attribute("Text"));
        Assert.Contains(section.Descendants(Avalonia + "TextBlock"),
            block => (string?)block.Attribute("Text") == "{i18n:Translate {x:Static appLoc:AppUiKeys.NoCollections}}");
    }

    [Fact]
    public void RootGrid_KeepsSaveCancelFooterOutOfTheContentRow()
    {
        var document = XDocument.Parse(ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml"));
        var rootGrid = Assert.Single(document.Root!.Elements(Avalonia + "Grid"));

        Assert.Equal("*,Auto", (string?)rootGrid.Attribute("RowDefinitions"));

        var footer = Assert.Single(rootGrid.Elements(Avalonia + "Border"),
            border => (string?)border.Attribute("Grid.Row") == "1");
        Assert.Contains("ConfirmCommand", footer.ToString(), StringComparison.Ordinal);
        Assert.Contains("OnCancelClicked", footer.ToString(), StringComparison.Ordinal);

        var contentGrid = Assert.Single(rootGrid.Elements(Avalonia + "Grid"));
        Assert.Contains(contentGrid.Descendants(Avalonia + "ScrollViewer"),
            viewer => (string?)viewer.Attribute(Xaml2006 + "Name") == "ScanSettingsScrollViewer");
    }

    private static XElement GetScanSection() => GetSection("ShowScanSection");

    private static XElement GetSection(string visibilityFlag)
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);

        return Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding " + visibilityFlag + "}");
    }

    [Fact]
    public void CollectionsWindow_IsNoLongerASeparateDialog()
    {
        var root = FindRepoRoot();

        Assert.False(File.Exists(Path.Combine(root, "src", "SkyCD.App", "Views", "CollectionsWindow.axaml")));
        Assert.False(File.Exists(Path.Combine(root, "src", "SkyCD.App", "Views", "CollectionsWindow.axaml.cs")));
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var root = FindRepoRoot();
        var fullPath = Path.Combine([root, .. parts]);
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

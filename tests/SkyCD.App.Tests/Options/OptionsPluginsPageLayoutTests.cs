using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Guards the JetBrains-style Options → Plug-ins page: one search/filter toolbar, a single scrollable
/// installed + marketplace list, and the two contextual detail panes with their tabs.
/// </summary>
public sealed class OptionsPluginsPageLayoutTests
{
    [Fact]
    public void PluginsPage_HasSearchBarWithUpdateAllAndFilterFlyout()
    {
        var page = GetPluginsPage();
        var markup = page.ToString();

        Assert.Contains("Text=\"{Binding PluginSearchText", markup);
        Assert.Single(page.Descendants(), element => element.Name.LocalName == "SearchTextBox");
        Assert.Contains("Command=\"{Binding UpdateAllPluginsCommand}\"", markup);

        var filterFlyout = Assert.Single(page.Descendants(), element => element.Name.LocalName == "Flyout");
        var checkboxes = filterFlyout.Descendants().Where(element => element.Name.LocalName == "CheckBox");
        Assert.Collection(checkboxes,
            installed => Assert.Equal("{Binding IncludeInstalledPlugins, Mode=TwoWay}",
                (string?)installed.Attribute("IsChecked")),
            marketplace => Assert.Equal("{Binding IncludeMarketplacePlugins, Mode=TwoWay}",
                (string?)marketplace.Attribute("IsChecked")));
    }

    [Fact]
    public void PluginsPage_FilterTogglesSectionsIndependently()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        Assert.True(vm.ShowInstalledPluginSection);
        Assert.True(vm.ShowMarketplacePluginSection);

        vm.IncludeInstalledPlugins = false;
        Assert.False(vm.ShowInstalledPluginSection);
        Assert.True(vm.ShowMarketplacePluginSection);

        vm.IncludeMarketplacePlugins = false;
        Assert.False(vm.ShowInstalledPluginSection);
        Assert.False(vm.ShowMarketplacePluginSection);

        vm.IncludeInstalledPlugins = true;
        Assert.True(vm.ShowInstalledPluginSection);
        Assert.False(vm.ShowMarketplacePluginSection);
    }

    [Fact]
    public void PluginsPage_UsesOuterScrollWithTwoSectionHeaders()
    {
        var page = GetPluginsPage();

        var outerScroll = Assert.Single(page.Descendants().OfType<XElement>(),
            element => element.Name.LocalName == "ScrollViewer" &&
                       (string?)element.Attribute("VerticalScrollBarVisibility") == "Auto");
        var lists = outerScroll.Descendants().OfType<XElement>()
            .Where(element => element.Name.LocalName == "ListBox")
            .ToList();
        Assert.Equal(2, lists.Count);
        Assert.All(lists, list =>
            Assert.Equal("Disabled", (string?)list.Attribute("ScrollViewer.VerticalScrollBarVisibility")));

        var sections = page.Descendants().Where(element => element.Name.LocalName == "ExpansionItem").ToArray();
        Assert.Collection(sections,
            installed => Assert.Equal("{Binding InstalledPluginsHeader}", (string?)installed.Attribute("Header")),
            marketplace => Assert.Equal("{Binding MarketplacePluginsHeader}", (string?)marketplace.Attribute("Header")));

        // Issue #2418 moved plugin busy states onto the compact spinner, so the page keeps no progress bar.
        Assert.DoesNotMatch("ProgressBar", page.ToString());
        Assert.Contains(page.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowMarketplacePaneEmptyState}");
    }

    [Fact]
    public void PluginsPage_ShowsACompactSpinnerOnEachListWhileThatListLoads()
    {
        var page = GetPluginsPage();

        var loadingFlags = new[] { "IsPluginPathScanning", "IsMarketplaceLoading" };
        foreach (var loadingFlag in loadingFlags)
        {
            var busy = Assert.Single(page.Descendants().OfType<XElement>(),
                element => element.Name.LocalName == "StackPanel" &&
                           (string?)element.Attribute("IsVisible") == $"{{Binding {loadingFlag}}}");

            Assert.Equal("Horizontal", (string?)busy.Attribute("Orientation"));
            Assert.Equal("Polite", (string?)busy.Attribute("AutomationProperties.LiveSetting"));
            Assert.Equal("{DynamicResource SkySpaceXs}", (string?)busy.Attribute("Spacing"));

            // Issue #2493: each busy status owns its list area, centered 8 units below the top edge.
            Assert.Equal("{DynamicResource SkyGapTopSm}", (string?)busy.Attribute("Margin"));
            Assert.Equal("Center", (string?)busy.Attribute("HorizontalAlignment"));

            var spinner = Assert.Single(busy.Elements(), element => element.Name.LocalName == "PathIcon");
            Assert.Equal("spinner", (string?)spinner.Attribute("Classes"));
            Assert.Equal("{DynamicResource ThemeAccentBrush}", (string?)spinner.Attribute("Foreground"));

            var status = Assert.Single(busy.Elements(), element => element.Name.LocalName == "TextBlock");
            Assert.Equal("caption", (string?)status.Attribute("Classes"));
            Assert.Equal("Wrap", (string?)status.Attribute("TextWrapping"));
        }

        // Each section names the work it is waiting for instead of sharing one generic sentence.
        Assert.Contains(page.Descendants(),
            element => (string?)element.Attribute("Text") ==
                       "{i18n:Translate {x:Static appLoc:AppUiKeys.PluginScanInProgress}}");
        Assert.Contains(page.Descendants(),
            element => (string?)element.Attribute("Text") ==
                       "{i18n:Translate {x:Static appLoc:AppUiKeys.PluginMarketplaceListLoading}}");
    }

    [Fact]
    public void PluginsPage_ReportsAFailedScanInsteadOfBlamingTheFilter()
    {
        var page = GetPluginsPage();

        var failure = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Text") == "{i18n:Translate {x:Static appLoc:AppUiKeys.PluginScanFailed}}");

        var status = Assert.Single(page.Elements(), element => (string?)element.Attribute("Grid.Row") == "1");
        Assert.Same(status, failure.Parent);
        Assert.Contains(status.Elements(), element =>
            (string?)element.Attribute("Text") == "{Binding MarketplaceStatusMessage}");
        Assert.Equal("{Binding PluginScanFailed}", (string?)failure.Attribute("IsVisible"));
        Assert.Equal("{DynamicResource SkyErrorForeground}", (string?)failure.Attribute("Foreground"));
        Assert.Equal("False", (string?)failure.Attribute("IsHitTestVisible"));
    }

    [Fact]
    public void PluginsPage_BothListsDisableHorizontalScrollingSoRowsFitThePane()
    {
        var page = GetPluginsPage();

        var lists = page.Descendants().OfType<XElement>()
            .Where(element => element.Name.LocalName == "ListBox")
            .ToList();
        Assert.Equal(2, lists.Count);
        Assert.All(lists, list =>
            Assert.Equal("Disabled", (string?)list.Attribute("ScrollViewer.HorizontalScrollBarVisibility")));

        var outerScroll = Assert.Single(page.Descendants().OfType<XElement>(),
            element => element.Name.LocalName == "ScrollViewer" &&
                       (string?)element.Attribute("VerticalScrollBarVisibility") == "Auto");
        Assert.Equal("Disabled", (string?)outerScroll.Attribute("HorizontalScrollBarVisibility"));
    }

    [Fact]
    public void PluginsPage_EmptyStatesAreNonSelectableAndReplaceEmptyLists()
    {
        var page = GetPluginsPage();

        var installedEmpty = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Text") == "{i18n:Translate {x:Static appLoc:TextKeys.PluginFilterNoMatches}}");
        Assert.Equal("{Binding ShowInstalledPluginsEmptyState}", (string?)installedEmpty.Attribute("IsVisible"));
        Assert.Empty(installedEmpty.Elements());

        var marketplaceFilterEmpty = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Text") ==
            "{i18n:Translate {x:Static appLoc:TextKeys.PluginMarketplaceFilterNoMatches}}");
        Assert.Equal("{Binding ShowMarketplacePaneFilterEmptyState}",
            (string?)marketplaceFilterEmpty.Attribute("IsVisible"));

        foreach (var emptyState in new[] { installedEmpty, marketplaceFilterEmpty })
        {
            Assert.Equal("caption", (string?)emptyState.Attribute("Classes"));
            Assert.Equal("False", (string?)emptyState.Attribute("IsHitTestVisible"));
            Assert.Equal("Wrap", (string?)emptyState.Attribute("TextWrapping"));
            Assert.Equal("{DynamicResource ThemeForegroundLowBrush}", (string?)emptyState.Attribute("Foreground"));
            Assert.Equal("{DynamicResource SkyInsetSm}", (string?)emptyState.Attribute("Padding"));
        }

        var installedList = Assert.Single(page.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding FilteredPlugins}");
        Assert.Equal("{Binding !ShowInstalledPluginsEmptyState}", (string?)installedList.Attribute("IsVisible"));

        var marketplaceList = Assert.Single(page.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding FilteredMarketplacePlugins}");
        Assert.Equal("{Binding ShowMarketplacePaneList}", (string?)marketplaceList.Attribute("IsVisible"));
    }

    [Fact]
    public void PluginsPage_InstalledRowsToggleAndMarketplaceRowsExposeInstallAction()
    {
        var page = GetPluginsPage();

        var toggle = Assert.Single(page.Descendants().OfType<XElement>(),
            element => element.Name.LocalName == "ToggleSwitch");
        Assert.Equal("{Binding IsEnabled, Mode=TwoWay}", (string?)toggle.Attribute("IsChecked"));
        Assert.Equal(string.Empty, (string?)toggle.Attribute("OnContent"));
        Assert.Equal(string.Empty, (string?)toggle.Attribute("OffContent"));

        Assert.Contains(page.Descendants(),
            element => element.Name.LocalName == "Button" &&
                       (string?)element.Attribute("IsVisible") == "{Binding ShowPrimaryAction}" &&
                       ((string?)element.Attribute("Command"))?.Contains("RequestMarketplaceInstallCommand") == true &&
                       (string?)element.Attribute("CommandParameter") == "{Binding}");
    }

    [Fact]
    public void PluginsPage_UsesSharedDetailsForInstalledAndMarketplaceSelections()
    {
        var panes = GetPluginsPage().Descendants()
            .Where(element => element.Name.LocalName == "PluginDetailsView").ToArray();

        Assert.Equal(2, panes.Length);
        Assert.Equal("{Binding !IsMarketplaceBrowseSelected}", (string?)panes[0].Attribute("IsVisible"));
        Assert.Equal("{Binding IsMarketplaceBrowseSelected}", (string?)panes[1].Attribute("IsVisible"));
        Assert.Equal("marketplace", (string?)panes[1].Attribute("Classes"));

        var tabs = Assert.Single(GetDetailsView().Descendants(), element => element.Name.LocalName == "TabControl");
        var headers = tabs.Elements().Where(element => element.Name.LocalName == "TabItem")
            .Select(element => (string?)element.Attribute("Header")).ToArray();
        Assert.Equal(2, headers.Length);
        Assert.Contains(headers, header => header?.Contains("AppUiKeys.PluginTabOverview") == true);
        Assert.Contains(headers, header => header?.Contains("AppUiKeys.PluginTabAdditionalInfo") == true);
    }

    [Fact]
    public void PluginsPage_ReservesAnIconSlotOnEachRowAndInTheSharedHeader()
    {
        var page = GetPluginsPage();
        var installedRow = Assert.Single(page.Descendants(), element =>
            element.Name.LocalName == "Panel" && (string?)element.Attribute("Width") == "32" &&
            (string?)element.Attribute("Height") == "32");
        AssertBitmapAndFallback(installedRow, "ListIcon", "HasListBitmapIcon");

        var marketplaceRow = Assert.Single(page.Descendants(), element =>
            element.Name.LocalName == "Panel" && (string?)element.Attribute("Width") == "24" &&
            (string?)element.Attribute("Height") == "24");
        Assert.Contains("IconConverter.Instance", (string?)Assert.Single(marketplaceRow.Elements()).Attribute("Content"));

        var detailSlot = Assert.Single(GetDetailsView().Descendants(), element =>
            element.Name.LocalName == "Panel" &&
            (string?)element.Attribute("Width") == "{DynamicResource SkyDetailsHeaderIconSize}");
        Assert.Equal((string?)detailSlot.Attribute("Width"), (string?)detailSlot.Attribute("Height"));

        var glyph = AssertBitmapAndFallback(detailSlot, "SelectedPlugin.Icon", "SelectedPlugin.HasBitmapIcon");
        Assert.Equal("{DynamicResource SkyDetailsHeaderGlyphSize}", (string?)glyph.Attribute("Width"));
        Assert.Equal("{DynamicResource SkyDetailsHeaderGlyphSize}", (string?)glyph.Attribute("Height"));

        var marketplaceIcon = Assert.Single(detailSlot.Descendants(), element => element.Name.LocalName == "ContentControl");
        Assert.Contains("IconConverter.Instance", (string?)marketplaceIcon.Attribute("Content"));
    }

    private static XElement AssertBitmapAndFallback(XElement slot, string bitmapPath, string visibilityPath)
    {
        var bitmap = Assert.Single(slot.Descendants(), element => element.Name.LocalName == "Image");
        Assert.Contains(bitmapPath, (string?)bitmap.Attribute("Source"));
        Assert.Equal("HighQuality", (string?)bitmap.Attribute("RenderOptions.BitmapInterpolationMode"));
        Assert.Equal($"{{Binding {visibilityPath}}}", (string?)bitmap.Attribute("IsVisible"));

        var glyph = Assert.Single(slot.Descendants(), element => element.Name.LocalName == "PackIconControl");
        Assert.Contains("PackIconLucideKind.Puzzle", (string?)glyph.Attribute("Kind"));
        Assert.Equal($"{{Binding !{visibilityPath}}}", (string?)glyph.Attribute("IsVisible"));
        return glyph;
    }

    private static XDocument GetDetailsView() =>
        XDocument.Parse(ReadRepoFile("src", "SkyCD.App", "Views", "Options", "PluginDetailsView.axaml"));

    [Fact]
    public void PluginsPage_KeepsLiteralTypographyAndSpacingOutOfTheSplice()
    {
        var markup = GetPluginsPage().ToString() + GetDetailsView();

        Assert.DoesNotMatch(new Regex("(FontSize|Spacing|RowSpacing|ColumnSpacing)=\"[0-9.]+\""), markup);
        Assert.DoesNotMatch(new Regex("#[0-9A-Fa-f]{6,8}"), markup);
    }

    /// <summary>
    /// The plug-ins page occupies the old installed/marketplace block between the plugin list switch and the
    /// plugin settings section; slicing by those markers keeps the assertions independent of the rest of the window.
    /// </summary>
    private static XElement GetPluginsPage()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Options", "OptionsWindow.axaml");
        var document = XDocument.Parse(xaml);
        var page = Assert.Single(document.Descendants(),
            element => (string?)element.Attribute("IsVisible") == "{Binding ShowPluginListSection}");
        return page;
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

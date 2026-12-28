using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SkyCD.App.Tests;

public class Issue161UiContractTests
{
    [Fact]
    public void MainWindow_UsesSharedClassicToolbar()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");

        Assert.Contains("<ct:ClassicToolbar", xaml, StringComparison.Ordinal);
        Assert.Contains("<cl:BrowserItemsView", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SharedClassicToolbar_UsesItemsCollection()
    {
        var controlXaml = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbar.axaml");
        var controlCode = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbar.axaml.cs");
        var itemInterface = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "IClassicToolbarItem.cs");
        var buttonType = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbarButton.cs");
        var separatorType = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbarSeparator.cs");
        var appXaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");
        var appCode = ReadRepoFile("src", "SkyCD.App", "Views", "Toolbar", "MainWindow.Toolbar.cs");

        Assert.Contains("ItemsSource=\"{Binding Items, ElementName=Root}\"", controlXaml, StringComparison.Ordinal);
        Assert.Contains("AvaloniaList<IClassicToolbarItem>", controlCode, StringComparison.Ordinal);
        Assert.Contains("interface IClassicToolbarItem", itemInterface, StringComparison.Ordinal);
        Assert.Contains("IClassicToolbarItem", buttonType, StringComparison.Ordinal);
        Assert.Contains("IClassicToolbarItem", separatorType, StringComparison.Ordinal);
        Assert.Contains("<ct:ClassicToolbar x:Name=\"MainToolbar\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("var button = new ClassicToolbarButton", appCode, StringComparison.Ordinal);
        Assert.Contains("toolbar.Items.Add(button)", appCode, StringComparison.Ordinal);
        Assert.Contains("toolbar.Items.Add(new ClassicToolbarSeparator", appCode, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesWindow_UsesSharedTabsAndPropertiesGridControl()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "PropertiesWindow.axaml");

        Assert.Contains("<TabControl", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"GeneralTabContent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"InfoTabContent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("<g:SkyGrid", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SharedSkyGrid_SupportsDictionaryDataAndProjectedRows()
    {
        var controlXaml = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Grids", "SkyGrid.axaml");
        var controlCode = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Grids", "SkyGrid.axaml.cs");
        var appXaml = ReadRepoFile("src", "SkyCD.App", "Views", "PropertiesWindow.axaml");

        Assert.Contains("PropertiesDataProperty", controlCode, StringComparison.Ordinal);
        Assert.Contains("IReadOnlyDictionary<string, object?>", controlCode, StringComparison.Ordinal);
        Assert.DoesNotContain("<Button", controlXaml, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding InfoRows}\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{i18n:Translate {x:Static appLoc:AppUiKeys.Property}}\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{i18n:Translate {x:Static appLoc:AppUiKeys.Value}}\"", appXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SharedCustomControls_AvoidHardcodedColorLiterals()
    {
        var files = new[]
        {
            ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbar.axaml"),
            ComponentSource.Read("SkyCD.UI.Components", "Controls", "Grids", "SkyGrid.axaml"),
            ComponentSource.Read("SkyCD.UI.Components", "Controls", "Lists", "BrowserItemsView.axaml")
        };

        foreach (var xaml in files)
        {
            Assert.DoesNotMatch(new Regex("#[0-9A-Fa-f]{3,8}"), xaml);
        }
    }

    [Fact]
    public void SharedSkyGrid_IsGenericAndTemplateDriven()
    {
        var controlXaml = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Grids", "SkyGrid.axaml");
        var controlCode = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Grids", "SkyGrid.axaml.cs");
        var browserItemsViewXaml = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Lists", "BrowserItemsView.axaml");
        var browserItemsViewCode = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Lists", "BrowserItemsView.axaml.cs");

        Assert.Contains("PART_HeaderScrollViewer", controlXaml, StringComparison.Ordinal);
        Assert.Contains("HeaderProperty", controlCode, StringComparison.Ordinal);
        Assert.Contains("SelectedItemsSourceProperty", controlCode, StringComparison.Ordinal);
        Assert.Contains("PropertiesDataProperty", controlCode, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"Name\"", controlXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"Type\"", controlXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"Size\"", controlXaml, StringComparison.Ordinal);
        Assert.Contains("<gr:SkyGrid x:Name=\"DetailsGrid\"", browserItemsViewXaml, StringComparison.Ordinal);
        Assert.Contains("detailsGrid.Header = BuildDetailsHeaderContent", browserItemsViewCode, StringComparison.Ordinal);
        Assert.Contains("detailsGrid.ItemTemplate = BuildDetailsRowTemplate", browserItemsViewCode, StringComparison.Ordinal);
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

        throw new InvalidOperationException("Could not locate repository root.");
    }
}

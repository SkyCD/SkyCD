using System;
using System.IO;
using Xunit;

namespace SkyCD.App.Tests;

public class MainWindowLayoutParityTests
{
    [Fact]
    public void MainWindow_MatchesLegacyInitialProportionsAndSplitter()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");

        Assert.Contains("Width=\"503\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Height=\"273\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MinWidth=\"320\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MinHeight=\"200\"", xaml, StringComparison.Ordinal);

        Assert.Contains("<ColumnDefinition Width=\"{StaticResource SkyMainSidebarWidth}\" MinWidth=\"50\" />", xaml, StringComparison.Ordinal);
        Assert.Contains("<ColumnDefinition Width=\"3\" />", xaml, StringComparison.Ordinal);

        Assert.Contains("<GridSplitter Grid.Column=\"1\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Width=\"3\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Background=\"{DynamicResource ThemeControlMidBrush}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Background=\"#CFCFCF\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_TreeView_ProvidesScrollingAndTooltips()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");

        Assert.Contains("ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ScrollViewer.VerticalScrollBarVisibility=\"Auto\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ToolTip.Tip=\"{Binding Title}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Width=\"16\" Height=\"16\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void TreeViewStyles_ProvidesLegacyVisualTreatmentAndThemeIntegration()
    {
        var stylesXaml = ReadRepoFile("src", "SkyCD.App", "Styles", "TreeViewStyles.axaml");
        var appXaml = ReadRepoFile("src", "SkyCD.App", "App.axaml");

        Assert.Contains("<StyleInclude Source=\"avares://SkyCD.App/Styles/TreeViewStyles.axaml\" />", appXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"TreeViewItem\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Property=\"MinHeight\" Value=\"24\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"TreeViewItem:selected /template/ Border#SelectionBorder\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"TreeViewItem:selected:focus", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Value=\"{DynamicResource TreeViewActiveSelectionBackgroundBrush}\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Value=\"{DynamicResource TreeViewActiveSelectionForegroundBrush}\"", stylesXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Selector=\"TreeViewItem:pointerover /template/ Border#SelectionBorder\"", stylesXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_RestoresSavedTreePaneWidth_WhenValid()
    {
        var csCode = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindowBoundsResolver.cs");

        Assert.Contains("savedTreeWidth > 0", csCode, StringComparison.Ordinal);
        Assert.DoesNotContain("is >= 160", csCode, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_Toolbar_UsesTheProjectGlyphDictionaryAndCompactStructure()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");
        var toolbarCommands = ReadRepoFile("src", "SkyCD.Presentation", "ViewModels", "Toolbar", "MainWindowViewModel.Toolbar.cs");

        // Issue #933 replaced the three legacy PNGs with project-owned vector glyphs for every command.
        Assert.Contains("ToolbarIconKeys.NewCatalog", toolbarCommands, StringComparison.Ordinal);
        Assert.Contains("ToolbarIconKeys.OpenCatalog", toolbarCommands, StringComparison.Ordinal);
        Assert.Contains("ToolbarIconKeys.SaveCatalog", toolbarCommands, StringComparison.Ordinal);
        Assert.DoesNotContain("/Assets/new.png", toolbarCommands, StringComparison.Ordinal);

        Assert.DoesNotContain("/Assets/add-from-media.png", toolbarCommands, StringComparison.Ordinal);
        Assert.DoesNotContain("/Assets/add-from-folder.png", toolbarCommands, StringComparison.Ordinal);
        Assert.DoesNotContain("/Assets/add-from-internet.png", toolbarCommands, StringComparison.Ordinal);

        // Ensure 68-DIP minwidth override and wide padding were removed from the view
        Assert.DoesNotContain("MinWidth=\"68\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ButtonStyles_ToolbarButton_ProvidesPaintedSurfaceAndAccessKeys()
    {
        var stylesXaml = ComponentSource.Read("SkyCD.UI.Components", "Styles", "ButtonStyles.axaml");
        var appXaml = ReadRepoFile("src", "SkyCD.App", "App.axaml");

        Assert.Contains("<ui:SkyCdTheme />", appXaml, StringComparison.Ordinal);
        Assert.Contains("avares://SkyCD.UI.Components/Styles/ButtonStyles.axaml",
            ComponentSource.Read("SkyCD.UI.Components", "Styles", "SkyCdComponentStyles.axaml"), StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("<AccessText", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Border Name=\"PART_ButtonBorder\"", stylesXaml, StringComparison.Ordinal);

        // Issue #933: the 16px icon slot comes from the design tokens, not a literal size.
        Assert.Contains("Name=\"PART_Image\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Width=\"{DynamicResource SkyIconSize}\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton:pointerover\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton:pressed\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton:checked\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton:focus-visible\"", stylesXaml, StringComparison.Ordinal);
        Assert.Contains("Selector=\"ct|ClassicToolbarButton:disabled\"", stylesXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_Toolbar_AppliesLiveToggleStateFromViewModel()
    {
        var wiring = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml.cs");
        var appCode = ReadRepoFile("src", "SkyCD.App", "Views", "Toolbar", "MainWindow.Toolbar.cs");

        // Issue #1004: a toggle changed from the menu or a shortcut updates the rendered button in place.
        Assert.Contains("IsToggle = descriptor.IsToggle", appCode, StringComparison.Ordinal);
        Assert.Contains("IsChecked = descriptor.IsChecked", appCode, StringComparison.Ordinal);
        Assert.Contains("subscribedViewModel.ToolbarStateChanged += OnToolbarStateChanged;", wiring, StringComparison.Ordinal);
        Assert.Contains("MainToolbar.SetCheckedState(command.Id, command.IsChecked);", appCode, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new.png")]
    [InlineData("open.png")]
    [InlineData("save.png")]
    public void ToolbarIconAssets_AreValidPngFiles(string fileName)
    {
        var root = FindRepoRoot();
        var filePath = Path.Combine(root, "src", "SkyCD.App", "Assets", fileName);

        Assert.True(File.Exists(filePath), $"File {filePath} does not exist.");
        var bytes = File.ReadAllBytes(filePath);
        Assert.True(bytes.Length > 8);

        // PNG Magic: 0x89, 'P', 'N', 'G', 0x0D, 0x0A, 0x1A, 0x0A
        byte[] expectedPngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.Equal(expectedPngHeader, bytes[..8]);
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

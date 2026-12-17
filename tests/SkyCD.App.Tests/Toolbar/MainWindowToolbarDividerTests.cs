using System;
using System.IO;
using Xunit;

namespace SkyCD.App.Tests;

public class MainWindowToolbarDividerTests
{
    [Fact]
    public void MainWindow_TopToolbarDivider_SpansTheWholeWidthBelowTheDock()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");

        var dockEnd = xaml.IndexOf("</ct:ToolbarDockPanel>", StringComparison.Ordinal);
        Assert.True(dockEnd >= 0, "The top toolbar dock must exist.");

        var divider = xaml.IndexOf("<Border", dockEnd, StringComparison.Ordinal);
        Assert.True(divider > dockEnd, "A divider must follow the top toolbar dock.");
        var dividerEnd = xaml.IndexOf('>', divider);
        Assert.True(dividerEnd > divider, "The divider tag must be well-formed.");
        var dividerTag = xaml[divider..(dividerEnd + 1)];

        Assert.Contains("DockPanel.Dock=\"Top\"", dividerTag, StringComparison.Ordinal);
        Assert.Contains("Height=\"1\"", dividerTag, StringComparison.Ordinal);
        Assert.Contains("Background=\"{DynamicResource ThemeBorderLowBrush}\"", dividerTag, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_BottomToolbarDock_UsesAFullWidthDividerOnlyWhenItHostsToolbars()
    {
        var xaml = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml");
        var code = ReadRepoFile("src", "SkyCD.App", "Views", "Toolbar", "MainWindow.Toolbar.cs");

        Assert.Contains("<Border x:Name=\"BottomToolbarDivider\"", xaml, StringComparison.Ordinal);
        Assert.Contains("BorderBrush=\"{DynamicResource ThemeBorderLowBrush}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("BorderThickness=\"0\">", xaml, StringComparison.Ordinal);
        Assert.Contains("<ct:ToolbarDockPanel x:Name=\"BottomToolbarDock\" />", xaml, StringComparison.Ordinal);
        Assert.Contains("new Thickness(0, 1, 0, 0)", code, StringComparison.Ordinal);
        Assert.Contains("UpdateBottomToolbarDivider();", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ClassicToolbar_DoesNotPaintItsOwnEdgeLine()
    {
        var xaml = ComponentSource.Read("SkyCD.UI.Components", "Controls", "Toolbars", "ClassicToolbar.axaml");

        Assert.DoesNotContain("BorderThickness", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderBrush", xaml, StringComparison.Ordinal);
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

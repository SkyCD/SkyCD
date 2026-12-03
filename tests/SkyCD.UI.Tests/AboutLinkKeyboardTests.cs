using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AboutLinkKeyboardTests
{
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void AboutLinksCanBeTabbedToAndActivated(int tabIndex)
    {
        var opened = new List<string>();
        var vm = new AboutDialogViewModel { SelectedTabIndex = tabIndex };
        var window = new AboutWindow(opened.Add) { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tabs = window.FindControl<TabControl>("MainTabs")!;
            var selected = Assert.IsType<TabItem>(tabs.ContainerFromIndex(tabIndex));
            Assert.True(selected.Focus());
            var links = window.GetVisualDescendants().OfType<HyperlinkButton>()
                .Where(link => link.IsEffectivelyVisible && (link.Classes.Contains("RepositoryLink") || link.Classes.Contains("ThanksLink"))).ToArray();
            var expected = tabIndex == 0
                ? new[] { "mailto:skycd@mekdrop.name" }
                : new[]
                {
                    "https://www.freeware-base.de/heim-und-hobby/verwaltung/skycd",
                    "https://sourceforge.net/projects/skycd/",
                    "https://www.softpedia.com/get/Others/File-CD-DVD-Catalog/SkyCD.shtml"
                };
            Assert.Equal(expected.Length, links.Length);
            foreach (var link in links)
            {
                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
                Dispatcher.UIThread.RunJobs();
                Assert.Same(link, window.FocusManager?.GetFocusedElement());
                Assert.Contains(":focus-visible", link.Classes);
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            }

            Assert.Equal(expected, opened);
            Assert.True(window.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }
}

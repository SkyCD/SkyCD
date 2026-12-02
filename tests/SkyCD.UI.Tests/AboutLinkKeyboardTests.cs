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
    [AvaloniaFact]
    public void OverviewLinksCanBeTabbedToAndActivatedWithoutOpeningExternalApps()
    {
        var opened = new List<string>();
        var window = new AboutWindow(opened.Add) { DataContext = new AboutDialogViewModel() };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tabs = window.FindControl<TabControl>("MainTabs")!;
            var overview = Assert.IsType<TabItem>(tabs.ContainerFromIndex(0));
            Assert.True(overview.Focus());
            var links = window.GetVisualDescendants().OfType<HyperlinkButton>()
                .Where(link => link.Classes.Contains("RepositoryLink") && link.IsEffectivelyVisible).ToArray();
            Assert.Equal(4, links.Length);

            foreach (var link in links)
            {
                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
                Dispatcher.UIThread.RunJobs();

                Assert.Same(link, window.FocusManager?.GetFocusedElement());
                Assert.Contains(":focus-visible", link.Classes);
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            }

            Assert.Equal([
                "https://github.com/SkyCD/SkyCD",
                "https://sourceforge.net/projects/skycd/",
                "http://skycd.sf.net",
                "mailto:skycd@mekdrop.name"
            ], opened);
            Assert.True(window.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }
}

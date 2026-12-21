using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class PluginMenuRenderingTests
{
    [AvaloniaFact]
    public async Task MenuBarRendersPluginSubmenusWithLocalizedLabelsAndVisibility()
    {
        var root = new TestMenuItem("demo.root", "Plugin actions")
        {
            Submenus =
            [
                new TestMenuItem("demo.first", "Localized action") { Icon = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6\"/></svg>"u8.ToArray() },
                new TestMenuItem("demo.hidden", "Hidden") { Visible = (_, _) => Task.FromResult(false) },
                new TestMenuItem("demo.second", "Second action") { SeparatorBefore = true }
            ]
        };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog([], menuExtensionManager: new MenuExtensionManager([new TestPlugin(root)]));
        await vm.RefreshPluginMenuStateAsync();
        var menu = new Menu
        {
            ItemsSource = vm.TopMenuItems
        };
        menu.Classes.Add("plugin-menu");
        var window = new Window { Width = 503, Height = 273, Content = menu };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var parent = Assert.IsType<MenuItem>(menu.ContainerFromIndex(vm.TopMenuItems.Count - 1));
            Assert.Equal("Plugin actions", parent.Header);
            Assert.True(parent.Bounds.Width > 0);
            parent.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            var items = Enumerable.Range(0, parent.ItemCount).Select(index => Assert.IsType<MenuItem>(parent.ContainerFromIndex(index))).ToArray();
            Assert.Equal("Localized action", items[0].Header);
            Assert.IsType<Image>(items[0].Icon);
            Assert.False(Assert.Single(items, item => Equals(item.Header, "Hidden")).IsVisible);
            Assert.True(Assert.Single(items, item => Equals(item.Header, "-")).IsVisible);
            Assert.True(Assert.Single(items, item => Equals(item.Header, "Second action")).Bounds.Width > 0);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class TestPlugin(TestMenuItem item) : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [item];
    }
}

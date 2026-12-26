using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AboutPresentationTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void License_RemainsReadableSelectableAndScrollable(bool dark)
    {
        using var workspace = new TestWorkspace();
        var license = string.Join('\n', Enumerable.Repeat("A sample license line", 80));
        workspace.CreateFile("LICENSE", license);
        var vm = new AboutDialogViewModel("SkyCD", "1.0", "", baseDirectory: workspace.Root)
        {
            SelectedTabIndex = 4
        };
        var window = new AboutWindow
        {
            Width = 620,
            Height = 300,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            DataContext = vm
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var text = window.FindControl<TextBox>("LicenseText")!;
            var scroll = window.FindControl<ScrollViewer>("LicenseScroll")!;
            Assert.True(text.IsReadOnly);
            Assert.Equal(license, text.Text);
            text.SelectAll();
            Assert.Equal(0, text.SelectionStart);
            Assert.Equal(license.Length, text.SelectionEnd);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Offset.Y > 0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("en", false)]
    [InlineData("en", true)]
    [InlineData("lt", false)]
    [InlineData("lt", true)]
    public void Thanks_CompactLayoutKeepsEveryCreditReachable(string cultureName, bool dark)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
        var vm = new AboutDialogViewModel { SelectedTabIndex = 1 };
        var window = new AboutWindow
        {
            Height = 300,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            DataContext = vm
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var scroll = window.FindControl<ScrollViewer>("ThanksScroll")!;
            var cards = window.GetVisualDescendants().OfType<Border>().Where(card => card.Classes.Contains("ThanksCard")).ToArray();
            Assert.Equal(5, cards.Length);
            Assert.All(cards, card => Assert.True(card.Bounds.Width > 0 && card.Bounds.Height > 0));
            var tabs = window.FindControl<TabControl>("MainTabs")!;
            var scrollbar = Assert.Single(scroll.GetVisualDescendants().OfType<ScrollBar>(), bar => bar.IsVisible);
            var cardsRight = cards.Max(card => card.TranslatePoint(new Point(card.Bounds.Width, 0), scroll)!.Value.X);
            var scrollbarLeft = scrollbar.TranslatePoint(new Point(0, 0), scroll)!.Value.X;
            Assert.Equal(tabs.Padding.Left, scrollbarLeft - cardsRight, precision: 1);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            var last = cards.OrderByDescending(card => card.TranslatePoint(new Point(0, 0), scroll)!.Value.Y).First();
            var bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), scroll)!.Value.Y;
            Assert.True(bottom <= scroll.Viewport.Height + 1, $"Last credit ends at {bottom}; viewport height is {scroll.Viewport.Height}.");
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
        }
    }
}

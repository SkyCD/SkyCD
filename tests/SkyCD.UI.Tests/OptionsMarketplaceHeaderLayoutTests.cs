using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Disclosure;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsMarketplaceHeaderLayoutTests
{
    [AvaloniaFact]
    public void MarketplaceHeadingAndToggleFitTheMinimumWindow()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.SelectedSettingCategory = vm.SettingCategories.Single(category => category.Id == "plugins");
        vm.SetPlugins([]);
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            window.Width = 700;
            window.Height = 460;
            window.SetRenderScaling(1.25);
            Dispatcher.UIThread.RunJobs();

            var heading = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                label => label.IsEffectivelyVisible && label.Text == vm.MarketplacePluginsHeader);
            var header = heading.GetVisualAncestors().OfType<Grid>().First();
            var toggle = header.GetVisualAncestors().OfType<ToggleButton>().First();
            Assert.True(toggle.IsEffectivelyVisible);
            Assert.Equal(vm.MarketplaceSectionToggleLabel, ToolTip.GetTip(toggle));
            Assert.Equal(vm.MarketplacePluginsHeader, AutomationProperties.GetName(toggle));
            var iconSlot = Assert.Single(header.Children.OfType<Border>());
            var chevron = Assert.IsAssignableFrom<Control>(iconSlot.Child);
            Assert.True(chevron.IsEffectivelyVisible);
            Assert.NotEmpty(chevron.Transitions!);
            chevron.Transitions = null;
            Assert.Equal(1, chevron.RenderTransform!.Value.M11, precision: 3);
            AssertChevronAlignment(heading, iconSlot, chevron);

            var expandLabel = vm.MarketplaceSectionToggleLabel;
            var titlePoint = heading.TranslatePoint(new(heading.Bounds.Width / 2, heading.Bounds.Height / 2), window);
            Assert.NotNull(titlePoint);
            window.MouseDown(titlePoint.Value, MouseButton.Left);
            window.MouseUp(titlePoint.Value, MouseButton.Left);
            Assert.True(vm.IsMarketplaceSectionExpanded);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(expandLabel, ToolTip.GetTip(toggle));
            Assert.Equal(vm.MarketplaceSectionToggleLabel, ToolTip.GetTip(toggle));
            Assert.NotNull(chevron.RenderTransform);
            Assert.Equal(-1, chevron.RenderTransform.Value.M11, precision: 3);
            AssertChevronAlignment(heading, iconSlot, chevron);

            var padding = heading.Padding;
            using var layout = new TextLayout(heading.Text!,
                new Typeface(heading.FontFamily, heading.FontStyle, heading.FontWeight, heading.FontStretch),
                heading.FontSize, heading.Foreground, textWrapping: TextWrapping.Wrap,
                maxWidth: heading.Bounds.Width - padding.Left - padding.Right);
            var availableHeight = heading.Bounds.Height - padding.Top - padding.Bottom;

            Assert.True(availableHeight + 0.1 >= layout.Height,
                $"The heading needs {layout.Height}px but its text area is {availableHeight}px high.");
            Assert.True(iconSlot.Bounds.Right <= header.Bounds.Width + 0.1);
            Assert.True(toggle.Bounds.Width > header.Bounds.Width);

            Assert.True(toggle.Focus());
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.False(vm.IsMarketplaceSectionExpanded);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task InstalledAndMarketplaceExpandIndependently()
    {
        using var vm = new OptionsDialogViewModel(["English"]);
        vm.RestoreSettingCategory("plugins");
        vm.SetPlugins([]);
        var window = new OptionsWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var sections = window.GetVisualDescendants().OfType<ExpansionItem>().ToArray();
            Assert.Equal(2, sections.Length);
            var installed = Assert.Single(sections, section => Equals(section.Header, vm.InstalledPluginsHeader));
            var marketplace = Assert.Single(sections, section => Equals(section.Header, vm.MarketplacePluginsHeader));
            var installedBody = Assert.IsType<StackPanel>(installed.Content);
            var marketplaceBody = Assert.IsType<StackPanel>(marketplace.Content);
            Assert.Contains(installedBody, window.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));
            Assert.DoesNotContain(marketplaceBody, window.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));

            var header = Assert.Single(installed.GetVisualDescendants().OfType<ToggleButton>(), button => button.IsChecked == true);
            Assert.True(header.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsInstalledSectionExpanded);
            Assert.False(vm.IsMarketplaceSectionExpanded);
            await SettleExpansionAsync(installedBody, visible: false);
            Assert.DoesNotContain(installedBody, window.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));
            Assert.True(header.IsEffectivelyVisible);
            Assert.Equal(vm.InstalledSectionToggleLabel, ToolTip.GetTip(header));

            marketplace.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            await SettleExpansionAsync(marketplaceBody, visible: true);

            Assert.True(vm.IsMarketplaceSectionExpanded);
            Assert.DoesNotContain(installedBody, window.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));
            Assert.Contains(marketplaceBody, window.GetVisualDescendants().Where(control => control.IsEffectivelyVisible));
        }
        finally
        {
            window.Close();
        }
    }

    // ExpansionItem animates the content height for 300 ms; let the transition finish before checking visibility.
    private static async System.Threading.Tasks.Task SettleExpansionAsync(Control content, bool visible)
    {
        for (var attempt = 0; attempt < 10 && content.IsEffectivelyVisible != visible; attempt++)
        {
            await System.Threading.Tasks.Task.Delay(100);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void AssertChevronAlignment(TextBlock heading, Border iconSlot, Control chevron)
    {
        Assert.Equal(16, chevron.Bounds.Width);
        Assert.Equal(16, chevron.Bounds.Height);

        // A rotating square needs room for its diagonal at 45 degrees.
        var diagonal = System.Math.Sqrt(2) * chevron.Bounds.Width;
        Assert.True(iconSlot.Bounds.Width >= diagonal);
        Assert.True(iconSlot.Bounds.Height >= diagonal);
        Assert.InRange(chevron.Bounds.Center.X - iconSlot.Bounds.Width / 2, -0.5, 0.5);
        Assert.InRange(iconSlot.Bounds.Y + chevron.Bounds.Center.Y - heading.Bounds.Center.Y, -0.5, 0.5);
    }
}

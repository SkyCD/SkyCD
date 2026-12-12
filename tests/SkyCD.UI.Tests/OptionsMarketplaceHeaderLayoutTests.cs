using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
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
            var header = Assert.IsType<Grid>(heading.GetVisualParent());
            var toggle = Assert.Single(header.Children.OfType<Button>());
            Assert.True(toggle.IsEffectivelyVisible);
            Assert.Equal(vm.MarketplaceSectionToggleLabel, ToolTip.GetTip(toggle));
            Assert.Equal(vm.MarketplaceSectionToggleLabel, AutomationProperties.GetName(toggle));
            var icons = Assert.IsType<Panel>(toggle.Content).Children;
            Assert.True(icons[0].IsVisible);
            Assert.False(icons[1].IsVisible);

            var expandLabel = vm.MarketplaceSectionToggleLabel;
            vm.IsMarketplaceSectionExpanded = true;
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(expandLabel, ToolTip.GetTip(toggle));
            Assert.Equal(vm.MarketplaceSectionToggleLabel, ToolTip.GetTip(toggle));
            Assert.False(icons[0].IsVisible);
            Assert.True(icons[1].IsVisible);

            var padding = heading.Padding;
            using var layout = new TextLayout(heading.Text!,
                new Typeface(heading.FontFamily, heading.FontStyle, heading.FontWeight, heading.FontStretch),
                heading.FontSize, heading.Foreground, textWrapping: TextWrapping.Wrap,
                maxWidth: heading.Bounds.Width - padding.Left - padding.Right);
            var availableHeight = heading.Bounds.Height - padding.Top - padding.Bottom;

            Assert.True(availableHeight + 0.1 >= layout.Height,
                $"The heading needs {layout.Height}px but its text area is {availableHeight}px high.");
            Assert.True(toggle.Bounds.Right <= header.Bounds.Width + 0.1);
        }
        finally
        {
            window.Close();
        }
    }
}

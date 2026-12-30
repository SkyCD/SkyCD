using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #997 keeps the details header, the tab strip and the inset tab content of both detail panes
/// on the same left edge; the card content inset from #1000 lines the body up with the tab header text.
/// Issue #2513 puts the details icon on that edge with the plugin name right beside it, so the
/// installed and marketplace panes share one header shape.
/// </summary>
public sealed class OptionsPluginDetailAlignmentTests
{
    [AvaloniaFact]
    public void InstalledDetail_LeadsWithTheIconAndKeepsTheTitleBesideIt()
    {
        var viewModel = CreateViewModel(JsonPlugin("JSON"));
        var window = Show(new OptionsWindow { DataContext = viewModel, Width = 780, Height = 620 });
        try
        {
            var details = window.GetControl<PluginDetailsView>("InstalledPluginDetails");
            var tabs = details.GetControl<TabControl>("PluginDetailTabs");
            AssertDetailsHeader(details, tabs);
            AssertHeaderAlignsWithContent(tabs);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InstalledDetail_WrapsALongNameInsideTheDetailsPane()
    {
        var name = string.Join(" ", Enumerable.Repeat("Extraordinarily", 6));
        var viewModel = CreateViewModel(JsonPlugin(name));
        var window = Show(new OptionsWindow { DataContext = viewModel, Width = 700, Height = 520 });
        try
        {
            var details = window.GetControl<PluginDetailsView>("InstalledPluginDetails");
            var tabs = details.GetControl<TabControl>("PluginDetailTabs");
            var icon = details.GetControl<Panel>("PluginDetailsIconPanel");
            var title = details.GetControl<TextBlock>("PluginDetailsTitle");

            var iconOrigin = icon.TranslatePoint(new Point(0, 0), tabs)!.Value;
            var titleOrigin = title.TranslatePoint(new Point(0, 0), tabs)!.Value;

            Assert.True(titleOrigin.X >= iconOrigin.X + icon.Bounds.Width, "The title must never overlap the icon.");
            Assert.True(title.Bounds.Height > title.FontSize * 1.5, "A long name must wrap instead of staying on one line.");
            Assert.True(titleOrigin.X + title.Bounds.Width <= tabs.Bounds.Width + 0.5, "A long name must stay inside the details pane.");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InstalledDetail_ShowsTheGlyphFallbackWhenThePluginHasNoIcon()
    {
        var viewModel = CreateViewModel(JsonPlugin("JSON"));
        var window = Show(new OptionsWindow { DataContext = viewModel, Width = 780, Height = 620 });
        try
        {
            var details = window.GetControl<PluginDetailsView>("InstalledPluginDetails");
            var icon = details.GetControl<Panel>("PluginDetailsIconPanel");
            var bitmap = Assert.Single(icon.GetVisualDescendants().OfType<Image>());
            var glyph = Assert.Single(icon.GetVisualDescendants().OfType<IconPacks.Avalonia.PackIconControl>());

            Assert.False(bitmap.IsEffectivelyVisible);
            Assert.True(glyph.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MarketplaceDetail_UsesTheSameEdgesAsTheInstalledPane()
    {
        var viewModel = CreateViewModel(JsonPlugin("JSON"));
        var window = Show(new OptionsWindow { DataContext = viewModel, Width = 780, Height = 620 });
        try
        {
            viewModel.IsMarketplaceBrowseSelected = true;
            viewModel.SelectedMarketplacePlugin = new MarketplacePluginItem(new MarketplacePackage
            {
                SourceUri = new Uri("https://publisher.example/plugins.json"),
                PackageId = "acme.json",
                DisplayName = "JSON",
                Publisher = "Acme Publishing"
            });
            Dispatcher.UIThread.RunJobs();

            var details = window.GetControl<PluginDetailsView>("MarketplacePluginDetails");
            var tabs = details.GetControl<TabControl>("PluginDetailTabs");
            AssertDetailsHeader(details, tabs);
            AssertHeaderAlignsWithContent(tabs);
        }
        finally
        {
            window.Close();
        }
    }

    private static OptionsPluginItem JsonPlugin(string name) => new(
        name, "SkyCD", "json v1", id: "json", primaryExtension: "json", description: "Reads JSON catalogs");

    private static OptionsDialogViewModel CreateViewModel(OptionsPluginItem plugin)
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPlugins([plugin]);
        return viewModel;
    }

    private static void AssertDetailsHeader(PluginDetailsView details, TabControl tabs)
    {
        var icon = details.GetControl<Panel>("PluginDetailsIconPanel");
        var title = details.GetControl<TextBlock>("PluginDetailsTitle");

        var iconOrigin = icon.TranslatePoint(new Point(0, 0), tabs)!.Value;
        var titleOrigin = title.TranslatePoint(new Point(0, 0), tabs)!.Value;

        Assert.InRange(Math.Abs(iconOrigin.X), 0, 0.5);
        Assert.True(icon.Bounds.Width > 0 && icon.Bounds.Height > 0);
        Assert.True(titleOrigin.X >= iconOrigin.X + icon.Bounds.Width, "The title must start right of the icon.");
        Assert.InRange(
            titleOrigin.Y,
            iconOrigin.Y - 0.5,
            iconOrigin.Y + icon.Bounds.Height - title.Bounds.Height + 0.5);
    }

    private static void AssertHeaderAlignsWithContent(TabControl tabs)
    {
        var firstHeader = Assert.IsType<TabItem>(tabs.Items[0]);
        var headerText = Assert.Single(firstHeader.GetVisualDescendants().OfType<TextBlock>());
        var headerX = headerText.TranslatePoint(new Point(0, 0), tabs)!.Value.X;

        var body = Assert.IsAssignableFrom<Control>(Assert.IsType<TabItem>(tabs.SelectedItem).Content);
        var bodyX = body.TranslatePoint(new Point(0, 0), tabs)!.Value.X;

        Assert.InRange(bodyX, headerX - 2, headerX + 2);
    }

    private static Window Show(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }
}

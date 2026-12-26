using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.App.Converters;
using SkyCD.App.Views;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class PluginIconConverterTests
{
    [AvaloniaTheory]
    [InlineData("./icon.ico", true)]
    [InlineData(null, true)]
    [InlineData("Lucide:Archive", false)]
    [InlineData("Lucide:missing-icon", false)]
    [InlineData(null, false)]
    public void Convert_UsesPublisherArtworkWhenAvailable(string? icon, bool hasBitmap)
    {
        var item = new MarketplacePluginItem(new MarketplacePackage
        {
            PackageId = "Example.Plugin",
            SourceUri = new Uri("https://example.com/plugins.json"),
            Icon = icon,
            IconPng = hasBitmap ? System.Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==") : null
        });

        var result = IconConverter.Instance.Convert(item, typeof(object), null, CultureInfo.InvariantCulture);

        if (hasBitmap)
        {
            Assert.IsType<Bitmap>(Assert.IsType<Image>(result).Source).Dispose();
        }
        else
        {
            var glyph = Assert.IsType<PackIconControl>(result);
            Assert.Equal(icon == "Lucide:Archive" ? PackIconLucideKind.Archive : PackIconLucideKind.Puzzle,
                glyph.Kind);
        }
    }

    [AvaloniaFact]
    public void Convert_ResolvesExtensionIcon()
    {
        var converter = IconConverter.Instance;

        var item = new MarketplacePluginItem(new MarketplacePackage
        {
            PackageId = "Example.Plugin",
            SourceUri = new Uri("https://example.com/plugins.json"),
            Icon = "ext:json"
        });

        var icon = converter.Convert(item, typeof(object), null, CultureInfo.InvariantCulture);

        Assert.NotNull(Assert.IsType<Image>(icon).Source);
    }

    [AvaloniaFact]
    public void Convert_WithoutIconKeyReturnsNull()
    {
        var converter = IconConverter.Instance;

        var icon = converter.Convert(null, typeof(object), null, CultureInfo.InvariantCulture);

        Assert.Null(icon);
    }

    [AvaloniaFact]
    public void InstalledPlugins_ShowNeutralGlyphWhenTheLibraryShipsNoIcon()
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPlugins(
        [
            new OptionsPluginItem("JSON", "SkyCD", "json v1", id: "json", primaryExtension: "json"),
            new OptionsPluginItem("Accounts", "SkyCD", "accounts v1", id: "accounts")
        ]);
        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var rowIcons = window.GetVisualDescendants()
                .OfType<PackIconControl>()
                .Where(icon => icon.DataContext is OptionsPluginItem)
                .ToArray();

            Assert.NotEmpty(rowIcons);
            Assert.All(rowIcons, icon =>
            {
                Assert.Equal(PackIconLucideKind.Puzzle, icon.Kind);
                Assert.True(icon.IsVisible);
            });

            Assert.All(window.GetVisualDescendants().OfType<Image>()
                .Where(image => image.DataContext is OptionsPluginItem), image => Assert.False(image.IsVisible));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InstalledPlugins_ShowTheIconEmbeddedInTheLibrary()
    {
        var icon = System.Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetPlugins([new OptionsPluginItem("JSON", "SkyCD", "json v1", id: "json", icon: icon)]);
        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var glyph = Assert.Single(window.GetVisualDescendants().OfType<PackIconControl>(),
                candidate => candidate.DataContext is OptionsPluginItem);
            Assert.Equal(PackIconLucideKind.Puzzle, glyph.Kind);
            Assert.False(glyph.IsVisible);

            var image = Assert.Single(window.GetVisualDescendants().OfType<Image>(),
                candidate => candidate.DataContext is OptionsPluginItem && candidate.Source is not null);
            Assert.True(image.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }
}

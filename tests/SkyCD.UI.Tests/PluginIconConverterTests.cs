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
using SkyCD.App.Icons;
using SkyCD.App.Views;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class PluginIconConverterTests
{
    [AvaloniaFact]
    public void LookupPlugins_HaveDistinctArtworkWhenTheirAssemblyIsUnavailable()
    {
        var ids = new[] { "skycd.metadata-media-lookup", "skycd.metadata-musicbrainz", "skycd.metadata-openlibrary" };
        var icons = ids.Select(id => Assert.IsType<byte[]>(LookupPluginArtwork.Resolve(id, null))).ToArray();
        Assert.Equal(ids.Length, icons.Select(System.Convert.ToBase64String).Distinct().Count());

        Assert.Null(LookupPluginArtwork.Resolve(ids[1], icons[1]));
        Assert.Null(LookupPluginArtwork.Resolve("other-plugin", null));
    }

    [AvaloniaTheory]
    [InlineData("./icon.ico", true)]
    [InlineData(null, true)]
    [InlineData("Lucide:Archive", false)]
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

        var result = new PluginIconConverter().Convert(item, typeof(object), null, CultureInfo.InvariantCulture);

        if (hasBitmap)
        {
            Assert.IsType<Bitmap>(result).Dispose();
        }
        else
        {
            Assert.Null(result);
        }
    }

    [AvaloniaFact]
    public void Convert_ResolvesExtensionIcon()
    {
        var converter = new PluginIconConverter();

        var icon = converter.Convert("ext:json", typeof(object), null, CultureInfo.InvariantCulture);

        Assert.NotNull(icon);
    }

    [AvaloniaFact]
    public void Convert_WithoutIconKeyReturnsNull()
    {
        var converter = new PluginIconConverter();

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

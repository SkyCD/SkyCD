using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.UI.Configuration;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CountryFlagTests
{
    [AvaloniaFact]
    public void FlagsMapFromIsoCodesToSpriteCells()
    {
        Assert.Equal(new PixelRect(0, 0, 42, 30), CountryFlags.GetCell("AD"));
        Assert.Equal(new PixelRect(42, 0, 42, 30), CountryFlags.GetCell("AE"));
        Assert.Equal(new PixelRect(15 * 42, 0, 42, 30), CountryFlags.GetCell("BA"));
        Assert.Equal(new PixelRect(0, 30, 42, 30), CountryFlags.GetCell("BB"));
        Assert.Equal(CountryFlags.GetCell("US"), CountryFlags.GetCell("us"));
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BQ")]
    [InlineData("ZZ")]
    public void CountriesWithoutAFlagAssetReturnNoCell(string? countryCode) =>
        Assert.Null(CountryFlags.GetCell(countryCode));

    [AvaloniaFact]
    public void SpriteAssetIsPackagedAtTheExpectedSize()
    {
        using var stream = AssetLoader.Open(new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/flags.png"));
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        var png = buffer.ToArray();
        // The headless platform reports a 1x1 stub bitmap, so read the PNG IHDR header instead.
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal(672, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(480, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
    }

    [AvaloniaFact]
    public void SelectedCountryShowsItsFlagInTheClosedComboBox()
    {
        var dialog = NewDialog("US");
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            Assert.NotNull(combo.ItemTemplate);
            Assert.IsType<RegionInfo>(combo.SelectedItem);
            Assert.Contains(combo.GetVisualDescendants().OfType<Image>(), image => image.Source is not null);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void CountriesWithoutAFlagStillShowTheirName()
    {
        var dialog = NewDialog("BQ");
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            var selected = Assert.IsType<RegionInfo>(combo.SelectedItem);
            Assert.DoesNotContain(combo.GetVisualDescendants().OfType<Image>(), image => image.Source is not null);
            Assert.Contains(combo.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == selected.DisplayName);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static LocationEditorWindow NewDialog(string countryCode) =>
        new("Archive", new LocationGeography(null, null, null) { CountryCode = countryCode }, null, LoadWorldMap);

    private static byte[] LoadWorldMap()
    {
        using var stream = AssetLoader.Open(
            new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/world-land-mercator.png"));
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

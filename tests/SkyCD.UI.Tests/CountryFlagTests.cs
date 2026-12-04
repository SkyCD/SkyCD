using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Flags.Icons;
using Flags.Icons.Avalonia;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.UI.Configuration;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class CountryFlagTests
{
    [AvaloniaTheory]
    [InlineData("US", FlagHubFlag.US)]
    [InlineData("us", FlagHubFlag.US)]
    [InlineData("GB", FlagHubFlag.GB)]
    [InlineData("LT", FlagHubFlag.LT)]
    [InlineData("BQ", FlagHubFlag.BQ)]
    public void KnownIsoCodesMapToTheirFlagHubArtwork(string countryCode, FlagHubFlag expected) =>
        Assert.Equal(expected, CountryFlagConverter.Resolve(countryCode));

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("EA")]
    [InlineData("ZZ")]
    [InlineData("12")]
    [InlineData("USA")]
    public void CodesWithoutFlagArtworkResolveToNone(string? countryCode) =>
        Assert.Equal(FlagHubFlag.None, CountryFlagConverter.Resolve(countryCode));

    [AvaloniaFact]
    public void SelectedCountryShowsMatchingFlagIconInTheClosedComboBox()
    {
        var dialog = NewDialog("US");
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            Assert.NotNull(combo.ItemTemplate);
            Assert.IsType<RegionInfo>(combo.SelectedItem);
            var icon = combo.GetVisualDescendants().OfType<FlagIcon>().FirstOrDefault();
            Assert.NotNull(icon);
            Assert.Equal(FlagHubFlag.US, icon!.FlagHub);
            Assert.NotNull(icon.Source);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void CountryWithoutFlagArtworkStillShowsItsName()
    {
        var dialog = NewDialog("EA");
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            var selected = Assert.IsType<RegionInfo>(combo.SelectedItem);
            var icon = combo.GetVisualDescendants().OfType<FlagIcon>().FirstOrDefault();
            Assert.NotNull(icon);
            Assert.Equal(FlagHubFlag.None, icon!.FlagHub);
            Assert.Null(icon.Source);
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

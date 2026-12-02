using System;
using System.Globalization;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationEditorWindow : Window
{
    private readonly Func<string, LocationGeography?, string?>? save;
    private readonly Lazy<Bitmap?> map;

    public LocationEditorWindow() : this(null, null, null)
    {
    }

    internal LocationEditorWindow(string? name, LocationGeography? geography,
        Func<string, LocationGeography?, string?>? save, Func<Bitmap?>? loadMap = null)
    {
        this.save = save;
        map = new Lazy<Bitmap?>(loadMap ?? LoadMap);
        InitializeComponent();
        Title = LocalizationService.Current.Get(name is null ? LocationsKeys.NewLocation : LocationsKeys.EditLocation);
        NameInput.Text = name;
        GeographicInput.IsChecked = geography is not null;
        AddressInput.Text = geography?.Address;
        LatitudeInput.Text = geography?.Latitude?.ToString("R", CultureInfo.CurrentCulture);
        LongitudeInput.Text = geography?.Longitude?.ToString("R", CultureInfo.CurrentCulture);
        GeographicInput.IsCheckedChanged += (_, _) => RefreshMap();
        LatitudeInput.TextChanged += (_, _) => RefreshMap();
        LongitudeInput.TextChanged += (_, _) => RefreshMap();
        Opened += (_, _) => NameInput.Focus();
        Closed += (_, _) =>
        {
            MapImage.Source = null;
            if (map.IsValueCreated)
            {
                map.Value?.Dispose();
            }
        };
        RefreshMap();
    }

    private void RefreshMap()
    {
        GeographicFields.IsVisible = GeographicInput.IsChecked == true;
        MapPanel.IsVisible = false;
        OpenMapButton.IsVisible = false;
        MapStatus.IsVisible = false;
        if (!GeographicFields.IsVisible)
        {
            return;
        }

        if (!TryReadCoordinates(out var latitude, out var longitude))
        {
            ShowMapStatus(CoordinatesEmpty ? LocationsKeys.CoordinatesRequired : LocationsKeys.CoordinatesInvalid);
            return;
        }

        OpenMapButton.IsVisible = true;
        if (map.Value is not { } bitmap)
        {
            ShowMapStatus(LocationsKeys.MapUnavailable);
            return;
        }

        MapImage.Source = bitmap;
        // Equirectangular projection matching the bundled 360 × 180 world preview.
        Canvas.SetLeft(MapMarker, longitude + 180 - MapMarker.Width / 2);
        Canvas.SetTop(MapMarker, 90 - latitude - MapMarker.Height / 2);
        MapPanel.IsVisible = true;
    }

    private void ShowMapStatus(string key)
    {
        MapStatus.Text = LocalizationService.Current.Get(key);
        MapStatus.IsVisible = true;
    }

    private bool CoordinatesEmpty =>
        string.IsNullOrWhiteSpace(LatitudeInput.Text) && string.IsNullOrWhiteSpace(LongitudeInput.Text);

    private bool TryReadCoordinates(out double latitude, out double longitude)
    {
        var latitudeValid = TryReadCoordinate(LatitudeInput.Text, out latitude);
        var longitudeValid = TryReadCoordinate(LongitudeInput.Text, out longitude);
        return latitudeValid && longitudeValid && LocationGeography.HasValidCoordinates(latitude, longitude);
    }

    private static bool TryReadCoordinate(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static Bitmap? LoadMap()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(
                "avares://SkyCD.Plugin.Feature.Locations/Assets/world-land.png"));
            return new Bitmap(stream);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        var name = NameInput.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            ShowError(LocalizationService.Current.Get(LocationsKeys.LocationNameRequired));
            return;
        }

        LocationGeography? geography = null;
        if (GeographicInput.IsChecked == true)
        {
            var address = AddressInput.Text?.Trim();
            if (TryReadCoordinates(out var latitude, out var longitude))
            {
                geography = new LocationGeography(address, latitude, longitude);
            }
            else if (CoordinatesEmpty)
            {
                geography = new LocationGeography(address, null, null);
            }
            else
            {
                ShowError(LocalizationService.Current.Get(LocationsKeys.CoordinatesInvalid));
                return;
            }
        }

        if (save?.Invoke(name, geography) is { } error)
        {
            ShowError(error);
            return;
        }

        Close();
    }

    private void ShowError(string error)
    {
        EditorError.Text = error;
        EditorError.IsVisible = true;
    }

    private async void OnOpenMapClicked(object? sender, RoutedEventArgs e)
    {
        if (!TryReadCoordinates(out var latitude, out var longitude))
        {
            return;
        }

        var url = FormattableString.Invariant(
            $"https://www.openstreetmap.org/?mlat={latitude}&mlon={longitude}#map=16/{latitude}/{longitude}");
        if (!await Launcher.LaunchUriAsync(new Uri(url)))
        {
            ShowMapStatus(LocationsKeys.BrowserUnavailable);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close();
}

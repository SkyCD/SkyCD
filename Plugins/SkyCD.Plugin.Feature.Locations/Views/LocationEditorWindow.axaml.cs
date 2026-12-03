using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.UI.Configuration;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationEditorWindow : Window
{
    private readonly Func<string, LocationGeography?, string?>? save;
    private readonly Bitmap? worldMap;
    private readonly bool useStreetMap;
    private readonly Func<LocationMapTile, CancellationToken, Task<Bitmap>> loadTile;
    private readonly Func<string?, string?, string?, CancellationToken, Task<LocationSearchResult[]>> findAddress;
    private readonly CancellationTokenSource lifetime = new();
    private Bitmap? streetMap;
    private LocationMapTile? streetTile;
    private CancellationTokenSource? tileRequest;
    private bool closed;
    private bool draggingMap;

    public LocationEditorWindow() : this(null, null, null)
    {
    }

    internal LocationEditorWindow(string? name, LocationGeography? geography,
        Func<string, LocationGeography?, string?>? save, Func<Bitmap?>? loadMap = null,
        Func<LocationMapTile, CancellationToken, Task<Bitmap>>? loadTile = null,
        Func<string?, string?, string?, CancellationToken, Task<LocationSearchResult[]>>? findAddress = null)
    {
        this.save = save;
        useStreetMap = loadMap is null || loadTile is not null;
        this.loadTile = loadTile ?? LocationMapSource.LoadTileAsync;
        this.findAddress = findAddress ?? LocationMapSource.FindAsync;
        InitializeComponent();
        Title = LocalizationService.Current.Get(name is null ? LocationsKeys.NewLocation : LocationsKeys.EditLocation);
        NameInput.Text = name;
        GeographicInput.IsChecked = geography is not null;
        var countries = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .DistinctBy(region => region.TwoLetterISORegionName)
            .OrderBy(region => region.DisplayName)
            .ToArray();
        CountryInput.ItemsSource = countries;
        CountryInput.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(RegionInfo.DisplayName));
        CountryInput.SelectedItem = countries.FirstOrDefault(region => region.TwoLetterISORegionName == geography?.CountryCode);
        CityInput.Text = geography?.City;
        AddressInput.Text = geography?.Address;
        FloorInput.Text = geography?.Floor;
        UnitInput.Text = geography?.Unit;
        LatitudeInput.Text = geography?.Latitude?.ToString("R", CultureInfo.CurrentCulture);
        LongitudeInput.Text = geography?.Longitude?.ToString("R", CultureInfo.CurrentCulture);
        GeographicInput.IsCheckedChanged += async (_, _) =>
        {
            RefreshMap();
            if (GeographicFields.IsEnabled)
            {
                await ShowStreetMapAsync();
            }
            else
            {
                tileRequest?.Cancel();
            }
        };
        LatitudeInput.TextChanged += (_, _) => RefreshMap();
        LongitudeInput.TextChanged += (_, _) => RefreshMap();
        worldMap = (loadMap ?? LoadMap)();
        Opened += async (_, _) =>
        {
            NameInput.Focus();
            await ShowStreetMapAsync();
        };
        Closed += (_, _) =>
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            MapImage.Source = null;
            worldMap?.Dispose();
            streetMap?.Dispose();
        };
        RefreshMap();
    }

    private void RefreshMap()
    {
        if (closed)
        {
            return;
        }

        GeographicFields.IsEnabled = GeographicInput.IsChecked == true;
        var valid = TryReadCoordinates(out var latitude, out var longitude);
        var showStreetMap = draggingMap ? MapImage.Source == streetMap && streetMap is not null
            : valid && streetTile is not null && streetTile == LocationMapTile.At(latitude, longitude);
        MapImage.Source = showStreetMap ? streetMap : worldMap;
        WorldAttribution.IsVisible = !showStreetMap && worldMap is not null;
        OsmAttribution.IsVisible = showStreetMap || SearchResults.ItemCount > 0;
        MapStatus.Text = MapImage.Source is null ? Translate(LocationsKeys.MapUnavailable)
            : !valid && !CoordinatesEmpty ? Translate(LocationsKeys.CoordinatesInvalid) : null;

        var (x, y) = showStreetMap && streetTile is { } tile
            ? tile.Position(latitude, longitude)
            : ((longitude + 180) / 360, (90 - latitude) / 180);
        MapMarker.IsVisible = valid && MapImage.Source is not null;
        var pinX = Math.Clamp(x, 0, 1) * MapCanvas.Width;
        var pinY = Math.Clamp(y, 0, 1) * MapCanvas.Height;
        var pointDown = pinY >= MapMarker.Height || pinY >= MapCanvas.Height / 2;
        MapMarker.RenderTransform = pointDown ? null : new Avalonia.Media.ScaleTransform(1, -1);
        Canvas.SetLeft(MapMarker, pinX - MapMarker.Width / 2);
        Canvas.SetTop(MapMarker, pointDown ? pinY - 42 : pinY - 2);
    }

    private static string Translate(string key) => LocalizationService.Current.Get(key);

    private void OnMapPressed(object? sender, PointerPressedEventArgs e)
    {
        if (MapImage.Source is null || !e.GetCurrentPoint(MapCanvas).Properties.IsLeftButtonPressed)
        {
            return;
        }

        draggingMap = true;
        e.Pointer.Capture(MapCanvas);
        PlacePin(e.GetPosition(MapCanvas));
        e.Handled = true;
    }

    private void OnMapMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Captured == MapCanvas && e.GetCurrentPoint(MapCanvas).Properties.IsLeftButtonPressed)
        {
            PlacePin(e.GetPosition(MapCanvas));
        }
    }

    private async void OnMapReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == MapCanvas)
        {
            PlacePin(e.GetPosition(MapCanvas));
            e.Pointer.Capture(null);
            await ShowStreetMapAsync();
        }
    }

    private void OnMapCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        draggingMap = false;
        RefreshMap();
    }

    private void PlacePin(Avalonia.Point point)
    {
        var x = Math.Clamp(point.X / MapCanvas.Width, 0, 1);
        var y = Math.Clamp(point.Y / MapCanvas.Height, 0, 1);
        var (latitude, longitude) = MapImage.Source == streetMap && streetTile is { } tile
            ? tile.Coordinates(x, y) : (90 - y * 180, x * 360 - 180);
        SetCoordinates(latitude, longitude);
    }

    private void SetCoordinates(double latitude, double longitude)
    {
        LatitudeInput.Text = latitude.ToString("R", CultureInfo.CurrentCulture);
        LongitudeInput.Text = longitude.ToString("R", CultureInfo.CurrentCulture);
        RefreshMap();
    }

    private async void OnCoordinateLostFocus(object? sender, RoutedEventArgs e) => await ShowStreetMapAsync();

    private async Task ShowStreetMapAsync()
    {
        if (closed || draggingMap || !useStreetMap || !GeographicFields.IsEnabled || !TryReadCoordinates(out var latitude, out var longitude) ||
            LocationMapTile.At(latitude, longitude) is not { } tile || streetTile == tile)
        {
            return;
        }

        tileRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        tileRequest = request;
        RefreshMap();
        var failed = false;
        try
        {
            var bitmap = await loadTile(tile, request.Token);
            if (closed || request.IsCancellationRequested || !TryReadCoordinates(out latitude, out longitude) || LocationMapTile.At(latitude, longitude) != tile)
            {
                bitmap.Dispose();
                return;
            }

            var old = streetMap;
            streetMap = bitmap;
            streetTile = tile;
            RefreshMap();
            old?.Dispose();
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException
            or ArgumentException or InvalidOperationException)
        {
            failed = true;
        }
        finally
        {
            if (ReferenceEquals(tileRequest, request))
            {
                tileRequest = null;
                if (!closed)
                {
                    RefreshMap();
                    if (failed && !request.IsCancellationRequested)
                    {
                        MapStatus.Text = Translate(LocationsKeys.StreetMapUnavailable);
                    }
                }
            }
        }
    }

    private string? CountryCode => (CountryInput.SelectedItem as RegionInfo)?.TwoLetterISORegionName;

    private async void OnSearchClicked(object? sender, RoutedEventArgs e)
    {
        var query = (Address: Clean(AddressInput.Text), City: Clean(CityInput.Text), Country: CountryCode);
        if (query.Address is null && query.City is null)
        {
            SearchStatus.Text = Translate(LocationsKeys.SearchEmpty);
            return;
        }

        SearchButton.IsEnabled = false;
        SearchResults.ItemsSource = null;
        SearchResults.IsEnabled = false;
        SearchStatus.Text = null;
        try
        {
            var results = await findAddress(query.Address, query.City, query.Country, lifetime.Token);
            if (closed || query != (Clean(AddressInput.Text), Clean(CityInput.Text), CountryCode))
            {
                return;
            }

            CityInput.ItemsSource = results.Select(result => result.City).OfType<string>().Distinct().ToArray();
            SearchResults.ItemsSource = results;
            SearchResults.IsEnabled = results.Length > 0;
            SearchStatus.Text = results.Length == 0 ? Translate(LocationsKeys.SearchNoMatches) : null;
            SearchResults.IsDropDownOpen = results.Length > 0 && GeographicFields.IsEnabled;
            RefreshMap();
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException
            or JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException or FormatException)
        {
            if (!closed)
            {
                SearchStatus.Text = Translate(LocationsKeys.SearchUnavailable);
            }
        }
        finally
        {
            if (!closed)
            {
                SearchButton.IsEnabled = true;
            }
        }
    }

    private async void OnSearchResultSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (SearchResults.SelectedItem is not LocationSearchResult result)
        {
            return;
        }

        CountryInput.SelectedItem = CountryInput.Items.OfType<RegionInfo>()
            .FirstOrDefault(region => region.TwoLetterISORegionName == result.CountryCode) ?? CountryInput.SelectedItem;
        CityInput.Text = result.City ?? CityInput.Text;
        AddressInput.Text = result.Address ?? AddressInput.Text;
        SetCoordinates(result.Latitude, result.Longitude);
        await ShowStreetMapAsync();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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
            var address = Clean(AddressInput.Text);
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
            geography = geography with
            {
                CountryCode = CountryCode,
                City = Clean(CityInput.Text),
                Floor = Clean(FloorInput.Text),
                Unit = Clean(UnitInput.Text)
            };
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
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close();
}

using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Configuration;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class LocationsEditorFocusTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void AddFocusesTheModalAndEscapeDiscardsChanges(double scaling)
    {
        using var sandbox = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", sandbox.Root);
        var repositories = new RepositoryManager(database);
        var state = new OpenCatalogState();
        state.Attach(Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>()));
        using var api = new LocationApiAdapter(state);
        for (var index = 0; index < 30; index++)
        {
            api.CreateLocation($"Shelf {index}");
        }

        var vm = new LocationsManagerViewModel(api);
        var view = new LocationsView { DataContext = vm };
        var window = new Window { Width = 600, Height = 300, Content = view };
        window.Show();
        try
        {
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);
            var add = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "+"));
            Assert.True(add.Focus());
            ControlAutomationPeer.CreatePeerForElement(add).GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();

            var dialog = Assert.IsType<LocationEditorWindow>(Assert.Single(window.OwnedWindows));
            var editor = Assert.IsType<TextBox>(dialog.FocusManager?.GetFocusedElement());
            Assert.Same(dialog.FindControl<TextBox>("NameInput"), editor);
            dialog.KeyTextInput("New shelf");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("New shelf", editor.Text);
            Assert.Equal(30, vm.Locations.Count);

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.OwnedWindows);
            Assert.Equal(30, api.GetLocations().Count);
            Assert.Same(add, window.FocusManager?.GetFocusedElement());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GeographicEditorCanSaveWithOrWithoutAnAvailableMap(bool hasCoordinates, bool mapAvailable)
    {
        var owner = new Window();
        owner.Show();
        var original = hasCoordinates
            ? new LocationGeography("Vilnius", 54.6872, 25.2797)
            : new LocationGeography("Vilnius", null, null);
        LocationGeography? saved = null;
        var dialog = new LocationEditorWindow("Archive", original, (_, details) =>
        {
            saved = details;
            return null;
        }, () => mapAvailable ? LoadWorldMap() : null);

        try
        {
            _ = dialog.ShowDialog(owner);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(mapAvailable, dialog.FindControl<Image>("MapImage")!.Source is not null);
            Assert.Equal(!mapAvailable, dialog.FindControl<TextBlock>("MapStatus")!.Text is not null);
            Assert.Equal(hasCoordinates && mapAvailable, dialog.FindControl<Control>("MapMarker")!.IsVisible);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(original, saved);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void TogglingGeographyKeepsTheLayoutAndDraggingTheMapSavesTheNewPin()
    {
        var original = new LocationGeography("High Street 1", null, null)
        {
            CountryCode = "GB",
            City = "Oxford",
            Floor = "-1",
            Unit = "B2"
        };
        LocationGeography? saved = null;
        var dialog = new LocationEditorWindow("Archive", original, (_, details) =>
        {
            saved = details;
            return null;
        }, LoadWorldMap);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var size = dialog.ClientSize;
            var checkbox = dialog.FindControl<CheckBox>("GeographicInput")!;
            var fields = dialog.FindControl<Grid>("GeographicFields")!;
            var canvas = dialog.FindControl<Canvas>("MapCanvas")!;
            var mapBounds = canvas.Bounds;
            var address = dialog.FindControl<TextBox>("AddressInput")!;
            checkbox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(size, dialog.ClientSize);
            Assert.Equal(mapBounds, canvas.Bounds);
            Assert.True(canvas.IsVisible);
            Assert.False(fields.IsEnabled);
            Assert.False(address.IsEffectivelyEnabled);
            checkbox.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(size, dialog.ClientSize);
            Assert.True(address.IsEffectivelyEnabled);
            Assert.Equal(original.Address, address.Text);

            var start = canvas.TranslatePoint(new Point(canvas.Width / 2, canvas.Height / 2), dialog)!.Value;
            var end = canvas.TranslatePoint(new Point(canvas.Width / 2 + 20, canvas.Height / 2 - 20), dialog)!.Value;
            dialog.MouseDown(start, MouseButton.Left);
            dialog.MouseMove(end, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            Assert.Equal(15, double.Parse(latitude.Text!, CultureInfo.CurrentCulture), 3);
            Assert.Equal(22.5, double.Parse(longitude.Text!, CultureInfo.CurrentCulture), 3);

            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original with
            {
                Latitude = double.Parse(latitude.Text!, CultureInfo.CurrentCulture),
                Longitude = double.Parse(longitude.Text!, CultureInfo.CurrentCulture)
            }, saved);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void SelectingAnAddressResultUpdatesTheAddressAndShowsItsStreetTile()
    {
        var match = new LocationSearchResult("Gedimino pr. 9, Vilnius", "LT", "Vilnius", "Gedimino pr. 9",
            54.6873532, 25.2817067);
        LocationMapTile? loadedTile = null;
        var dialog = new LocationEditorWindow("Office", new LocationGeography("Gedimino", null, null), null,
            LoadWorldMap,
            (tile, _) =>
            {
                loadedTile = tile;
                return Task.FromResult(LoadWorldMap());
            },
            (address, _, _, _) =>
            {
                Assert.Equal("Gedimino", address);
                return Task.FromResult<LocationSearchResult[]>([match]);
            });
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var find = dialog.FindControl<Button>("SearchButton")!;
            ControlAutomationPeer.CreatePeerForElement(find).GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();
            var results = dialog.FindControl<ComboBox>("SearchResults")!;
            Assert.True(results.IsEnabled);
            results.IsDropDownOpen = false;
            results.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(match.Address, dialog.FindControl<TextBox>("AddressInput")!.Text);
            Assert.Equal(match.City, dialog.FindControl<AutoCompleteBox>("CityInput")!.Text);
            Assert.Equal(match.CountryCode,
                Assert.IsType<RegionInfo>(dialog.FindControl<ComboBox>("CountryInput")!.SelectedItem).TwoLetterISORegionName);
            Assert.Equal(LocationMapTile.At(match.Latitude, match.Longitude), loadedTile);
            Assert.True(dialog.FindControl<Control>("OsmAttribution")!.IsVisible);
            var marker = dialog.FindControl<Control>("MapMarker")!;
            Assert.True(marker.IsVisible);
            Assert.True(marker.Bounds.Height >= 40);
            Assert.Equal(HorizontalAlignment.Right,
                dialog.FindControl<Control>("OsmAttribution")!.HorizontalAlignment);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static Avalonia.Media.Imaging.Bitmap LoadWorldMap()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/world-land.png"));
        return new Avalonia.Media.Imaging.Bitmap(stream);
    }
}

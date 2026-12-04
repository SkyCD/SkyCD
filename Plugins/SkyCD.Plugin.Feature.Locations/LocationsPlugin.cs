using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.UI.Localization;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Feature.Locations;

/// <summary>
/// First-party feature plugin that owns the storage-location UI. Location documents stay in the catalog and
/// the host keeps storage and inheritance resolution internal behind <see cref="ILocationApi"/>. Management
/// lives in the host's Options dialog as a contributed page rather than a floating window.
/// </summary>
public sealed class LocationsPlugin : IPluginCapability, ILocationApiConsumer, ICatalogFeaturePluginCapability,
    IPluginConfigurationCapability, ILocalizationPluginCapability
{
    private const string OptionsPageId = "locations";
    private const string ColumnKey = "location";

    private ILocationApi? locationApi;

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public void InitializeLocationApi(ILocationApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        if (locationApi is not null)
        {
            locationApi.Changed -= OnLocationsChanged;
        }

        locationApi = api;
        api.Changed += OnLocationsChanged;
    }

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(OptionsPageId, LocalizationService.Current.Get(LocationsKeys.Locations), Order: -50)];

    /// <inheritdoc />
    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Offers(request.ConfigurationId))
        {
            return Task.FromResult(new PluginConfigurationPage(
                () => new TextBlock
                {
                    Text = $"Unsupported configuration '{request.ConfigurationId}'.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                _ => Task.FromResult(new PluginConfigurationResult
                {
                    Success = false,
                    Error = $"Unsupported configuration '{request.ConfigurationId}'."
                })));
        }

        var api = locationApi
            ?? throw new InvalidOperationException("The locations page requires the host location API.");
        var draft = new LocationOptionsDraft(api);
        var viewModel = new LocationsManagerViewModel(draft);
        var view = new LocationsView { DataContext = viewModel, ApplyLocationEdits = draft.Apply };
        return Task.FromResult(new PluginConfigurationPage(
            () => view,
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

    private bool Offers(string configurationId) =>
        Configurations.Any(descriptor =>
            descriptor.ConfigurationId.Equals(configurationId, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogEntry> entries) => [];

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            ColumnKey,
            LocalizationService.Current.Get(LocationsKeys.LocationColumn),
            56,
            entry => locationApi?.GetEffectiveLocationName(entry.Id))
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        string? Value(CatalogEntry entry) => locationApi?.GetEffectiveLocationName(entry.Id);
        return
        [
            new(
                ColumnKey,
                LocalizationService.Current.Get(LocationsKeys.LocationColumn),
                entry => Value(entry) is not null,
                entry => Value(entry))
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() => [];

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogEntry entry,
        CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> GetTranslations() => Translations;

    private void OnLocationsChanged(object? sender, EventArgs args) => DataChanged?.Invoke(this, EventArgs.Empty);

    private static readonly Dictionary<string, string> English = new()
    {
        ["ui.Edit"] = "Edit",
        ["ui.NewLocation"] = "New location",
        ["ui.EditLocation"] = "Edit location",
        ["ui.Save"] = "Save",
        ["ui.Geographic"] = "Geographic location",
        ["ui.Address"] = "Address (optional)",
        ["ui.Latitude"] = "Latitude",
        ["ui.Longitude"] = "Longitude",
        ["ui.LatitudeInvalid"] = "Use −90 to 90.",
        ["ui.LongitudeInvalid"] = "Use −180 to 180.",
        ["ui.MapUnavailable"] = "The map preview is unavailable. You can still save the location.",
        ["ui.Country"] = "Country",
        ["ui.City"] = "City or town",
        ["ui.Floor"] = "Floor",
        ["ui.Unit"] = "Unit or room",
        ["ui.SearchNoMatches"] = "No exact match for this street address. Try the full street name, or drag the pin onto the building.",
        ["ui.SearchStreetOnly"] = "The street was found, but not the house number. Drag the pin onto the building.",
        ["ui.SearchUnavailable"] = "Address lookup failed. Check your connection, or drag the pin onto the building.",
        ["ui.PinHelp"] = "Click or drag on the map to place the pin.",
        ["ui.OsmAttribution"] = "© OpenStreetMap contributors",
        ["ui.StreetMapUnavailable"] = "Street map unavailable. The world map is still available.",
        ["ui.LookupHelp"] = "The street address, city and country are sent to Photon to find the location.",
        ["ui.LocationUpdated"] = "Location “{0}” updated.",
        ["ui.Locations"] = "Locations",
        ["ui.ManageHint"] = "Locations are stored in the catalog. An entry without its own location inherits the location of its parent.",
        ["ui.LocationColumn"] = "Location",
        ["ui.LocationName"] = "Location name",
        ["ui.Delete"] = "Delete",
        ["ui.MergeInto"] = "Merge into",
        ["ui.Merge"] = "Merge",
        ["ui.MergeLocations"] = "Merge locations",
        ["ui.MergeSummary"] = "Merge {0} into the selected location. Its {1} entries move with it.",
        ["ui.Cancel"] = "Cancel",
        ["ui.UsageCount"] = "{0} item(s)",
        ["ui.UsageColumn"] = "Usage",
        ["ui.AddLocationTooltip"] = "Add location",
        ["ui.DeleteLocationTooltip"] = "Delete selected location",
        ["ui.LocationNameRequired"] = "Enter a location name.",
        ["ui.LocationSaveFailed"] = "Could not save the location changes.",
        ["ui.LocationNameDuplicate"] = "Another location already uses the name \"{0}\".",
        ["ui.LocationNotFound"] = "The selected location no longer exists.",
        ["ui.CatalogUnavailable"] = "Open a catalog before managing locations.",
        ["ui.LocationCreated"] = "Location \"{0}\" created.",
        ["ui.LocationDeleted"] = "Location \"{0}\" deleted.",
        ["ui.LocationDeletedInUse"] = "Location \"{0}\" deleted; assignments for {1} item(s) were cleared.",
        ["ui.LocationMerged"] = "Location \"{0}\" merged into \"{1}\"."
    };

    private static readonly Dictionary<string, string> Lithuanian = new()
    {
        ["ui.Edit"] = "Redaguoti",
        ["ui.NewLocation"] = "Nauja vieta",
        ["ui.EditLocation"] = "Redaguoti vietą",
        ["ui.Save"] = "Išsaugoti",
        ["ui.Geographic"] = "Geografinė vieta",
        ["ui.Address"] = "Adresas (nebūtinas)",
        ["ui.Latitude"] = "Platuma",
        ["ui.Longitude"] = "Ilguma",
        ["ui.LatitudeInvalid"] = "Nuo −90 iki 90.",
        ["ui.LongitudeInvalid"] = "Nuo −180 iki 180.",
        ["ui.MapUnavailable"] = "Žemėlapio peržiūra negalima. Vietą vis tiek galite išsaugoti.",
        ["ui.Country"] = "Šalis",
        ["ui.City"] = "Miestas ar miestelis",
        ["ui.Floor"] = "Aukštas",
        ["ui.Unit"] = "Patalpa ar kambarys",
        ["ui.SearchNoMatches"] = "Šis gatvės adresas tiksliai nesutampa. Bandykite visą gatvės pavadinimą arba vilkite žymeklį ant pastato.",
        ["ui.SearchStreetOnly"] = "Rasta gatvė, bet ne namo numeris. Vilkite žymeklį ant pastato.",
        ["ui.SearchUnavailable"] = "Nepavyko sužinoti adreso. Patikrinkite ryšį arba vilkite žymeklį ant pastato.",
        ["ui.PinHelp"] = "Spustelėkite žemėlapį arba vilkite žymeklį.",
        ["ui.OsmAttribution"] = "© „OpenStreetMap“ bendraautoriai",
        ["ui.StreetMapUnavailable"] = "Gatvių žemėlapis nepasiekiamas. Galite naudoti pasaulio žemėlapį.",
        ["ui.LookupHelp"] = "Vietai nustatyti gatvės adresas, miestas ir šalis perduodami „Photon“ paslaugai.",
        ["ui.LocationUpdated"] = "Vieta „{0}“ atnaujinta.",
        ["ui.Locations"] = "Vietos",
        ["ui.ManageHint"] = "Vietos saugomos kataloge. Elementas be savo vietos paveldi tėvinio elemento vietą.",
        ["ui.LocationColumn"] = "Vieta",
        ["ui.LocationName"] = "Vietos pavadinimas",
        ["ui.Delete"] = "Pašalinti",
        ["ui.MergeInto"] = "Sujungti su",
        ["ui.Merge"] = "Sujungti",
        ["ui.MergeLocations"] = "Sujungti vietas",
        ["ui.MergeSummary"] = "Sujungti {0} su pasirinkta vieta. Kartu bus perkelti {1} įrašai.",
        ["ui.Cancel"] = "Atšaukti",
        ["ui.UsageCount"] = "Elementų: {0}",
        ["ui.UsageColumn"] = "Naudojimas",
        ["ui.AddLocationTooltip"] = "Pridėti vietą",
        ["ui.DeleteLocationTooltip"] = "Pašalinti pasirinktą vietą",
        ["ui.LocationNameRequired"] = "Įveskite vietos pavadinimą.",
        ["ui.LocationSaveFailed"] = "Nepavyko išsaugoti vietų pakeitimų.",
        ["ui.LocationNameDuplicate"] = "Kita vieta jau naudoja pavadinimą „{0}“.",
        ["ui.LocationNotFound"] = "Pasirinktos vietos kataloge jau nėra.",
        ["ui.CatalogUnavailable"] = "Prieš tvarkydami vietas atverkite katalogą.",
        ["ui.LocationCreated"] = "Vieta „{0}“ sukurta.",
        ["ui.LocationDeleted"] = "Vieta „{0}“ pašalinta.",
        ["ui.LocationDeletedInUse"] = "Vieta „{0}“ pašalinta; {1} elementų priskyrimai išvalyti.",
        ["ui.LocationMerged"] = "Vieta „{0}“ sujungta su „{1}“."
    };

    private static readonly IReadOnlyDictionary<string, string> Translations = new Dictionary<string, string>
    {
        ["en"] = Serialize(English),
        ["lt"] = Serialize(Lithuanian)
    };

    private static string Serialize(Dictionary<string, string> values) =>
        new SerializerBuilder().Build().Serialize(values);
}

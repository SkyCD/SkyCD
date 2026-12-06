using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>Short localization keys owned by the locations plugin, resolved in <see cref="Namespace"/>.</summary>
public static class LocationsKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(LocationsKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.locations";

    public const string Save = "common.save";
    public const string Cancel = "common.cancel";

    public const string NewLocation = "dialog.location_editor.new_title";
    public const string EditLocation = "dialog.location_editor.edit_title";
    public const string LocationName = "dialog.location_editor.name";
    public const string Geographic = "dialog.location_editor.geographic";
    public const string Address = "dialog.location_editor.address";
    public const string Country = "dialog.location_editor.country";
    public const string City = "dialog.location_editor.city";
    public const string Floor = "dialog.location_editor.floor";
    public const string Unit = "dialog.location_editor.unit";
    public const string Latitude = "dialog.location_editor.latitude";
    public const string Longitude = "dialog.location_editor.longitude";
    public const string LatitudeInvalid = "dialog.location_editor.latitude_invalid";
    public const string LongitudeInvalid = "dialog.location_editor.longitude_invalid";
    public const string MapUnavailable = "dialog.location_editor.map_unavailable";
    public const string StreetMapUnavailable = "dialog.location_editor.street_map_unavailable";
    public const string PinHelp = "dialog.location_editor.pin_help";
    public const string LookupHelp = "dialog.location_editor.lookup_help";
    public const string OsmAttribution = "dialog.location_editor.osm_attribution";
    public const string SearchNoMatches = "dialog.location_editor.search_no_matches";
    public const string SearchStreetOnly = "dialog.location_editor.search_street_only";
    public const string SearchUnavailable = "dialog.location_editor.search_unavailable";

    public const string DeleteLocationTitle = "dialog.delete_location.title";
    public const string DeleteLocationConfirm = "dialog.delete_location.confirm";
    public const string DeleteLocationInUseConfirm = "dialog.delete_location.confirm_in_use";

    public const string Locations = "window.locations.title";
    public const string ManageHint = "window.locations.hint";
    public const string NameColumn = "window.locations.name_column";
    public const string UsageColumn = "window.locations.usage_column";
    public const string UsageCount = "window.locations.usage_count";
    public const string AddLocationTooltip = "window.locations.add_tooltip";
    public const string EditLocationTooltip = "window.locations.edit_tooltip";
    public const string DeleteLocationTooltip = "window.locations.delete_tooltip";

    public const string LocationColumn = "column.catalog.location";

    public const string LocationNameRequired = "message.location.name_required";
    public const string LocationNameDuplicate = "message.location.name_duplicate";
    public const string LocationNotFound = "message.location.not_found";
    public const string CatalogUnavailable = "message.location.catalog_unavailable";
    public const string LocationSaveFailed = "message.location.save_failed";
    public const string LocationCreated = "message.location.created";
    public const string LocationUpdated = "message.location.updated";
    public const string LocationDeleted = "message.location.deleted";
    public const string LocationDeletedInUse = "message.location.deleted_in_use";
}

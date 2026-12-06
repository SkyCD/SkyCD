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

    public const string NewLocation = "dialog.locationEditor.newTitle";
    public const string EditLocation = "dialog.locationEditor.editTitle";
    public const string LocationName = "dialog.locationEditor.name";
    public const string Geographic = "dialog.locationEditor.geographic";
    public const string Address = "dialog.locationEditor.address";
    public const string Country = "dialog.locationEditor.country";
    public const string City = "dialog.locationEditor.city";
    public const string Floor = "dialog.locationEditor.floor";
    public const string Unit = "dialog.locationEditor.unit";
    public const string Latitude = "dialog.locationEditor.latitude";
    public const string Longitude = "dialog.locationEditor.longitude";
    public const string LatitudeInvalid = "dialog.locationEditor.latitudeInvalid";
    public const string LongitudeInvalid = "dialog.locationEditor.longitudeInvalid";
    public const string MapUnavailable = "dialog.locationEditor.mapUnavailable";
    public const string StreetMapUnavailable = "dialog.locationEditor.streetMapUnavailable";
    public const string PinHelp = "dialog.locationEditor.pinHelp";
    public const string LookupHelp = "dialog.locationEditor.lookupHelp";
    public const string OsmAttribution = "dialog.locationEditor.osmAttribution";
    public const string SearchNoMatches = "dialog.locationEditor.searchNoMatches";
    public const string SearchStreetOnly = "dialog.locationEditor.searchStreetOnly";
    public const string SearchUnavailable = "dialog.locationEditor.searchUnavailable";

    public const string DeleteLocationTitle = "dialog.deleteLocation.title";
    public const string DeleteLocationConfirm = "dialog.deleteLocation.confirm";
    public const string DeleteLocationInUseConfirm = "dialog.deleteLocation.confirmInUse";

    public const string Locations = "window.locations.title";
    public const string ManageHint = "window.locations.hint";
    public const string NameColumn = "window.locations.nameColumn";
    public const string UsageColumn = "window.locations.usageColumn";
    public const string UsageCount = "window.locations.usageCount";
    public const string AddLocationTooltip = "window.locations.addTooltip";
    public const string EditLocationTooltip = "window.locations.editTooltip";
    public const string DeleteLocationTooltip = "window.locations.deleteTooltip";

    public const string LocationColumn = "column.catalog.location";

    public const string LocationNameRequired = "message.location.nameRequired";
    public const string LocationNameDuplicate = "message.location.nameDuplicate";
    public const string LocationNotFound = "message.location.notFound";
    public const string CatalogUnavailable = "message.location.catalogUnavailable";
    public const string LocationSaveFailed = "message.location.saveFailed";
    public const string LocationCreated = "message.location.created";
    public const string LocationUpdated = "message.location.updated";
    public const string LocationDeleted = "message.location.deleted";
    public const string LocationDeletedInUse = "message.location.deletedInUse";
}

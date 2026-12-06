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

    public const string Locations = "ui.Locations";
    public const string ManageHint = "ui.ManageHint";
    public const string LocationColumn = "ui.LocationColumn";
    public const string LocationName = "ui.LocationName";
    public const string Cancel = "ui.Cancel";
    public const string UsageCount = "ui.UsageCount";
    public const string UsageColumn = "ui.UsageColumn";
    public const string AddLocationTooltip = "ui.AddLocationTooltip";
    public const string DeleteLocationTooltip = "ui.DeleteLocationTooltip";
    public const string DeleteLocationTitle = "ui.DeleteLocationTitle";
    public const string DeleteLocationConfirm = "ui.DeleteLocationConfirm";
    public const string DeleteLocationInUseConfirm = "ui.DeleteLocationInUseConfirm";
    public const string LocationNameRequired = "ui.LocationNameRequired";
    public const string LocationNameDuplicate = "ui.LocationNameDuplicate";
    public const string LocationNotFound = "ui.LocationNotFound";
    public const string CatalogUnavailable = "ui.CatalogUnavailable";
    public const string LocationSaveFailed = "ui.LocationSaveFailed";
    public const string LocationCreated = "ui.LocationCreated";
    public const string LocationDeleted = "ui.LocationDeleted";
    public const string LocationDeletedInUse = "ui.LocationDeletedInUse";
    public const string NewLocation = "ui.NewLocation";
    public const string EditLocation = "ui.EditLocation";
    public const string Save = "ui.Save";
    public const string Geographic = "ui.Geographic";
    public const string Address = "ui.Address";
    public const string Latitude = "ui.Latitude";
    public const string Longitude = "ui.Longitude";
    public const string LatitudeInvalid = "ui.LatitudeInvalid";
    public const string LongitudeInvalid = "ui.LongitudeInvalid";
    public const string MapUnavailable = "ui.MapUnavailable";
    public const string LocationUpdated = "ui.LocationUpdated";
    public const string Country = "ui.Country";
    public const string City = "ui.City";
    public const string Floor = "ui.Floor";
    public const string Unit = "ui.Unit";
    public const string SearchNoMatches = "ui.SearchNoMatches";
    public const string SearchStreetOnly = "ui.SearchStreetOnly";
    public const string SearchUnavailable = "ui.SearchUnavailable";
    public const string PinHelp = "ui.PinHelp";
    public const string OsmAttribution = "ui.OsmAttribution";
    public const string StreetMapUnavailable = "ui.StreetMapUnavailable";
    public const string LookupHelp = "ui.LookupHelp";
}

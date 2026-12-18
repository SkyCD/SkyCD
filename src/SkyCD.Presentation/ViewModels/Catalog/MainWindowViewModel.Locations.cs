using SkyCD.SDK.Capabilities.Catalog;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.UI.Configuration;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>
    /// Projects the resolved location name onto entries so legacy saved searches that still carry the
    /// retired <c>Location</c> field keep matching. Location editing and display are plugin-owned.
    /// </summary>
    private IReadOnlyList<CatalogDocument> ProjectLocations(IReadOnlyList<CatalogDocument> entries)
    {
        if (locationService is null)
        {
            return entries;
        }

        var all = GetAllCatalogEntries();
        locationService.ProjectLocations(all);
        var locations = new Dictionary<string, ItemLocation>(StringComparer.Ordinal);
        foreach (var entry in all)
        {
            if (entry.ProjectedLocation is { } location)
            {
                locations[entry.Id] = location;
            }
        }

        foreach (var entry in entries)
        {
            entry.SetProjectedLocation(locations.GetValueOrDefault(entry.Id));
        }

        return entries;
    }

    /// <summary>Returns catalog locations and optional presets for the add-to-list picker.</summary>
    public IReadOnlyList<LocationItemViewModel> GetLocationChoices(
        IReadOnlyList<LocationPresetRecord>? presets = null)
    {
        if (locationService is null)
        {
            return [];
        }

        var choices = locationService.GetLocations().Select(static location =>
            new LocationItemViewModel(location.Id, location.Name)).ToList();
        var names = choices.Select(static choice => choice.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets ?? [])
        {
            if (ReadLocationPreset(preset) is { } location && names.Add(location.Name))
            {
                choices.Add(new LocationItemViewModel($"preset:{preset.Id}", location.Name) { Preset = location });
            }
        }

        return choices.OrderBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Copies a selected preset into the active catalog, or returns the selected catalog location.</summary>
    public string? ResolveLocationChoice(LocationItemViewModel? choice)
    {
        if (choice?.Preset is { } preset)
        {
            return locationRepository?.GetOrCreateFromPreset(preset).Id;
        }

        return string.IsNullOrEmpty(choice?.LocationId) ? null : choice.LocationId;
    }

    private static LocationDocument? ReadLocationPreset(LocationPresetRecord preset)
    {
        string? ReadText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        if (ReadText(preset.Name) is not { } name)
        {
            return null;
        }

        var latitude = preset.Latitude;
        var longitude = preset.Longitude;
        if (!LocationGeography.HasValidCoordinates(latitude, longitude))
        {
            latitude = null;
            longitude = null;
        }

        var address = ReadText(preset.Address);
        var country = ReadText(preset.CountryCode);
        var city = ReadText(preset.City);
        var floor = ReadText(preset.Floor);
        var unit = ReadText(preset.Unit);
        return new LocationDocument
        {
            Name = name,
            IsGeographic = latitude.HasValue || address is not null || country is not null ||
                city is not null || floor is not null || unit is not null,
            Address = address,
            CountryCode = country,
            City = city,
            Floor = floor,
            Unit = unit,
            Latitude = latitude,
            Longitude = longitude
        };
    }
}

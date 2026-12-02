namespace SkyCD.UI.Configuration;

/// <summary>Host extension for geographic details used by the first-party Locations page.</summary>
public interface ILocationGeographyApi
{
    LocationGeography? GetGeography(string locationId);
    void SetGeography(string locationId, LocationGeography? geography);
}

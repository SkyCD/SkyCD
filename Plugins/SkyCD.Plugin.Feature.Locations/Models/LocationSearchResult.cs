namespace SkyCD.Plugin.Feature.Locations.Models;

internal sealed record LocationSearchResult(
    string Label, string? CountryCode, string? City, string? Address, double Latitude, double Longitude)
{
    public override string ToString() => Label;
}

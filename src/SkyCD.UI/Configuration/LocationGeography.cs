namespace SkyCD.UI.Configuration;

/// <summary>Optional details for a real-world storage location.</summary>
public sealed record LocationGeography(string? Address, double? Latitude, double? Longitude)
{
    public static bool HasValidCoordinates(double? latitude, double? longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}

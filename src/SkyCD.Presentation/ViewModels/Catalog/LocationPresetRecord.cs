using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Presentation.ViewModels;

/// <summary>One plugin-owned location preset stored in the Locations plugin table.</summary>
public sealed class LocationPresetRecord : IPluginRecord
{
    public string Id { get; set; } = string.Empty;
    public string? Name { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Address { get; set; }
    public string? CountryCode { get; set; }
    public string? City { get; set; }
    public string? Floor { get; set; }
    public string? Unit { get; set; }
}

using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Sources;

internal static class LocationMapSource
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
    static LocationMapSource() =>
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCD/3 (+https://github.com/SkyCD/SkyCD)");

    public static async Task<LocationSearchResult[]> FindAsync(
        string address, string city, string countryCode, CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString($"{address}, {city}");
        var url = $"https://photon.komoot.io/api/?limit=8&q={query}&countrycode={Uri.EscapeDataString(countryCode)}";
        using var stream = await Client.GetStreamAsync(url, cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return document.RootElement.GetProperty("features").EnumerateArray()
            .Select(ReadResult).OfType<LocationSearchResult>().Distinct().ToArray();
    }

    private static LocationSearchResult? ReadResult(JsonElement feature)
    {
        var point = feature.GetProperty("geometry").GetProperty("coordinates");
        var longitude = point[0].GetDouble();
        var latitude = point[1].GetDouble();
        if (!LocationGeography.HasValidCoordinates(latitude, longitude))
        {
            return null;
        }

        var properties = feature.GetProperty("properties");
        string? Read(string key) => properties.TryGetProperty(key, out var value) ? value.GetString() : null;
        var name = Read("name");
        var street = Read("street");
        var type = Read("type");
        var city = Read("city") ?? (type is "city" or "town" or "village" or "municipality" ? name : null);
        var address = street is null ? (type is "street" or "house" ? name : null)
            : string.Join(" ", new[] { street, Read("housenumber") }.OfType<string>());
        return address is null ? null : new LocationSearchResult(Read("countrycode"), city, address, latitude, longitude);
    }
}

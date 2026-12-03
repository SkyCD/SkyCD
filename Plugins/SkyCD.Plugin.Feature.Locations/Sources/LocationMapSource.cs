using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Sources;

internal static class LocationMapSource
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly string TileCache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "location-map");

    static LocationMapSource() =>
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCD/3 (+https://github.com/SkyCD/SkyCD)");

    public static async Task<LocationSearchResult[]> FindAsync(
        string? address, string? city, string? countryCode, CancellationToken cancellationToken)
    {
        var query = string.Join(", ", new[] { address, city }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var url = $"https://photon.komoot.io/api/?limit=8&q={Uri.EscapeDataString(query)}";
        if (!string.IsNullOrEmpty(countryCode))
        {
            url += "&countrycode=" + Uri.EscapeDataString(countryCode);
        }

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
        var label = string.Join(", ", new[] { address ?? name, Read("district"), city, Read("state"), Read("country") }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());
        return label.Length == 0 ? null
            : new LocationSearchResult(label, Read("countrycode"), city, address, latitude, longitude);
    }

    public static async Task<Bitmap> LoadTileAsync(LocationMapTile tile, CancellationToken cancellationToken)
    {
        var file = Path.Combine(TileCache, FormattableString.Invariant($"{LocationMapTile.Zoom}-{tile.X}-{tile.Y}.png"));
        try
        {
            if (File.GetLastWriteTimeUtc(file) > DateTime.UtcNow)
            {
                return new Bitmap(file);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Recover from a missing or damaged cache entry by downloading the tile.
        }

        using var response = await Client.GetAsync(
            FormattableString.Invariant($"https://tile.openstreetmap.org/{LocationMapTile.Zoom}/{tile.X}/{tile.Y}.png"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        using var stream = new MemoryStream(data);
        var bitmap = new Bitmap(stream);
        var now = DateTimeOffset.UtcNow;
        var cacheControl = response.Headers.CacheControl;
        var expiry = cacheControl?.MaxAge is { } maxAge
            ? now + maxAge - (response.Headers.Age ?? TimeSpan.Zero)
            : response.Content.Headers.Expires ?? now.AddDays(7);
        if (cacheControl?.NoStore != true && cacheControl?.NoCache != true && expiry > now)
        {
            TryCache(file, data, expiry.UtcDateTime);
        }

        return bitmap;
    }

    private static void TryCache(string file, byte[] data, DateTime expiry)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(TileCache);
            try
            {
                File.WriteAllBytes(temporary, data);
                File.SetLastWriteTimeUtc(temporary, expiry);
                File.Move(temporary, file, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The preview can still use the downloaded tile.
        }
    }
}

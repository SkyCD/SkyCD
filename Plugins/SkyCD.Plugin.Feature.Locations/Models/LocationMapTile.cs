using System;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal readonly record struct LocationMapTile(int X, int Y)
{
    public const int Zoom = 17;
    private const int TileCount = 1 << Zoom;
    private const double MaxLatitude = 85.0511287798066;

    public static LocationMapTile? At(double latitude, double longitude)
    {
        if (Math.Abs(latitude) > MaxLatitude)
        {
            return null;
        }

        var (x, y) = Project(latitude, longitude);
        return new LocationMapTile(Math.Clamp((int)x, 0, TileCount - 1), Math.Clamp((int)y, 0, TileCount - 1));
    }

    public (double X, double Y) Position(double latitude, double longitude)
    {
        var (x, y) = Project(latitude, longitude);
        return (x - X, y - Y);
    }

    public (double Latitude, double Longitude) Coordinates(double x, double y) =>
        (Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (Y + y) / TileCount))) * 180 / Math.PI,
            (X + x) / TileCount * 360 - 180);

    private static (double X, double Y) Project(double latitude, double longitude)
    {
        var radians = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        return ((longitude + 180) / 360 * TileCount,
            (1 - Math.Asinh(Math.Tan(radians)) / Math.PI) / 2 * TileCount);
    }
}

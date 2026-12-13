using System;
using System.IO;
using System.Security.Cryptography;
using Avalonia.Platform;

namespace SkyCD.App.Icons;

internal static class LookupPluginArtwork
{
    // Discovery stores the largest PNG frame from the plugin's ICO.
    private const string SharedFrameHash = "88ADCB0AAF540FFCC8DF68CC750F6E4E5E0AF5C3B1A3E0828F8823EFB40B154C";

    internal static byte[]? Resolve(string pluginId, byte[]? icon)
    {
        var artwork = pluginId.ToLowerInvariant() switch
        {
            "skycd.metadata-media-lookup" => MediaLookup,
            "skycd.metadata-musicbrainz" => MusicBrainz,
            "skycd.metadata-openlibrary" => OpenLibrary,
            _ => null
        };

        return artwork is not null &&
               (icon is null || Convert.ToHexString(SHA256.HashData(icon)) == SharedFrameHash)
            ? artwork.Value
            : null;
    }

    private static readonly Lazy<byte[]> MediaLookup = new(() => Read("media-lookup"));
    private static readonly Lazy<byte[]> MusicBrainz = new(() => Read("musicbrainz"));
    private static readonly Lazy<byte[]> OpenLibrary = new(() => Read("openlibrary"));

    private static byte[] Read(string name)
    {
        using var resource = AssetLoader.Open(new Uri($"avares://SkyCD.App/Assets/PluginIcons/{name}.png"));
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        return buffer.ToArray();
    }
}

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Marketplace.Exceptions;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Plugin.Runtime.Marketplace.Transport;

namespace SkyCD.Plugin.Runtime.Marketplace.Services;

/// <summary>Fetches publisher-owned marketplace artwork and caches it for the lifetime of the catalog snapshot.</summary>
public sealed class MarketplacePluginArtwork : IDisposable
{
    private readonly HttpsPluginSourceFetcher fetcher = HttpsPluginSourceFetcher.CreateDefault(
        new PluginCatalogOptions { RequestTimeout = TimeSpan.FromSeconds(4) });
    private readonly object cacheGate = new();
    private DateTimeOffset cachedAt;
    private ConcurrentDictionary<Uri, byte[]> cachedIcons = new();

    public async Task<PluginCatalogSnapshot> LoadAsync(PluginCatalogSnapshot snapshot, CancellationToken cancellationToken)
    {
        ConcurrentDictionary<Uri, byte[]> icons;
        lock (cacheGate)
        {
            if (cachedAt != snapshot.ResolvedAt)
            {
                cachedAt = snapshot.ResolvedAt;
                cachedIcons = new ConcurrentDictionary<Uri, byte[]>();
            }

            icons = cachedIcons;
        }

        var packages = snapshot.Packages.ToArray();
        await Parallel.ForEachAsync(Enumerable.Range(0, packages.Length), new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = 12
        }, async (index, token) =>
        {
            var package = packages[index];
            if (GetIconUri(package) is not { } uri)
            {
                return;
            }

            if (icons.TryGetValue(uri, out var icon))
            {
                if (icon.Length > 0)
                {
                    packages[index] = package with { IconPng = icon };
                }

                return;
            }

            try
            {
                var bytes = await fetcher.GetBytesAsync(uri, PluginIconResolver.MaxIconBytes,
                    "image/vnd.microsoft.icon", token).ConfigureAwait(false);
                using var stream = new MemoryStream(bytes, writable: false);
                var frame = PluginIconResolver.ReadFrames(stream)
                    .MinBy(static frame => Math.Abs(frame.Size - 64));
                if (frame is not null && frame.Png.Length >= 24 &&
                    frame.Png.AsSpan(12, 4).SequenceEqual("IHDR"u8) &&
                    BinaryPrimitives.ReadUInt32BigEndian(frame.Png.AsSpan(16, 4)) == frame.Size &&
                    BinaryPrimitives.ReadUInt32BigEndian(frame.Png.AsSpan(20, 4)) == frame.Size)
                {
                    icons.TryAdd(uri, frame.Png);
                    packages[index] = package with { IconPng = frame.Png };
                    return;
                }
            }
            catch (Exception exception) when (exception is PluginSourceUnavailableException or
                       PluginSourceProtocolException or PluginSourceResponseTooLargeException)
            {
                // Artwork is optional even when the publisher URL is unavailable.
            }

            icons.TryAdd(uri, []);
        }).ConfigureAwait(false);

        return snapshot with { Packages = packages };
    }

    internal static Uri? GetIconUri(MarketplacePackage package)
    {
        var icon = package.Icon?.Trim();
        if (icon is { Length: <= 255 } && icon.StartsWith("./", StringComparison.Ordinal) &&
            icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && icon.Length > "./.ico".Length &&
            IsFileName(icon[2..]) &&
            package.SourceUri.IsAbsoluteUri && package.SourceUri.Scheme == Uri.UriSchemeHttps &&
            string.IsNullOrEmpty(package.SourceUri.UserInfo))
        {
            return Uri.TryCreate(package.SourceUri, icon, out var publisherIcon) ? publisherIcon : null;
        }

        var id = package.PackageId;
        if (!string.IsNullOrEmpty(icon) ||
            id.Length > 100 || !id.StartsWith("SkyCD.Plugin.", StringComparison.OrdinalIgnoreCase) ||
            !IsFileName(id) ||
            !package.SourceUri.IsAbsoluteUri ||
            !string.Equals(package.SourceUri.AbsoluteUri, $"https://skycd.github.io/{id}/plugins.json",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Preserve the repository's casing from its Pages URL for the case-sensitive source path.
        var repository = package.SourceUri.Segments[1].TrimEnd('/');
        return new Uri($"https://raw.githubusercontent.com/SkyCD/{repository}/main/src/{repository}/Assets/icon.ico");
    }

    public void Dispose() => fetcher.Dispose();

    private static bool IsFileName(string value) =>
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}

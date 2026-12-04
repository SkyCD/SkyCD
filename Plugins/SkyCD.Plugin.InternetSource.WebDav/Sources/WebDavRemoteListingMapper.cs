using System;
using System.Collections.Generic;

using SkyCD.Presentation.Scanning;
using global::WebDav;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.WebDav.Sources;

/// <summary>
/// Maps WebDAV multistatus resources onto the catalog's <see cref="RemoteEntry"/> (#625).
/// The 207 Multi-Status parsing belongs to WebDav.Client; href resolution, percent-decoding
/// and collection semantics are applied here before the entries reach the shared traversal.
/// </summary>
public static class WebDavRemoteListingMapper
{
    public static IReadOnlyList<RemoteEntry> Map(
        IEnumerable<WebDavResource?>? resources,
        string directoryPath,
        Uri requestUri)
    {
        var entries = new List<RemoteEntry>();
        if (resources is null)
        {
            return entries;
        }

        foreach (var resource in resources)
        {
            var entry = MapItem(resource, directoryPath, requestUri);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    /// <summary>
    /// Projects one multistatus response. Returns null for the collection's own record, the
    /// protocol self/parent records, and anything that is not a direct member of the listed
    /// collection (Depth: 1 members are the collection path plus one segment).
    /// </summary>
    public static RemoteEntry? MapItem(WebDavResource? resource, string directoryPath, Uri requestUri)
    {
        if (resource is null || string.IsNullOrWhiteSpace(resource.Uri))
        {
            return null;
        }

        var rawHref = resource.Uri.Trim().TrimEnd('/');
        if (rawHref.Length == 0)
        {
            return null;
        }

        var rawSlash = rawHref.LastIndexOf('/');
        var rawName = rawSlash < 0 ? rawHref : rawHref[(rawSlash + 1)..];
        if (rawName is "." or "..")
        {
            return null;
        }

        // Hrefs may be relative ("file.txt", "sub/") or absolute ("/pub/docs/file.txt") and are
        // usually percent-encoded; resolve against the request URI before taking the name.
        if (!Uri.TryCreate(requestUri, resource.Uri, out var resolved))
        {
            return null;
        }

        var itemPath = DecodePath(resolved);
        var directory = FtpPath.NormalizeSlashSeparated(directoryPath);
        if (itemPath is null || itemPath == directory)
        {
            return null;
        }

        var slash = itemPath.LastIndexOf('/');
        var parent = slash <= 0 ? "/" : itemPath[..slash];
        if (parent != directory)
        {
            return null;
        }

        var name = itemPath[(slash + 1)..];
        var isDirectory = resource.IsCollection || resolved.AbsolutePath.EndsWith('/');
        var size = isDirectory ? 0 : Math.Max(0, resource.ContentLength ?? 0);

        return new RemoteEntry(
            name,
            itemPath,
            directory,
            isDirectory,
            size,
            null,
            ModifiedUtc(resource));
    }

    /// <summary>The resource timestamp normalized to UTC, or null when the server did not report one.</summary>
    private static DateTime? ModifiedUtc(WebDavResource resource)
    {
        var modified = resource.LastModifiedDate;
        if (modified is null || modified == DateTime.MinValue)
        {
            return null;
        }

        return modified.Value.Kind switch
        {
            DateTimeKind.Utc => modified,
            DateTimeKind.Local => modified.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(modified.Value, DateTimeKind.Utc),
        };
    }

    internal static string? DecodePath(Uri uri)
    {
        // Split the escaped path before decoding so encoded characters cannot change ancestry.
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            for (var index = 0; index < segments.Length; index++)
            {
                var name = Uri.UnescapeDataString(segments[index]);
                if (name is "." or ".." || name.IndexOfAny(['/', '\0']) >= 0)
                {
                    return null;
                }

                segments[index] = name;
            }
        }
        catch (UriFormatException)
        {
            return null;
        }

        return "/" + string.Join('/', segments);
    }
}

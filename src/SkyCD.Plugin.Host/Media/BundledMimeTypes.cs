using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Bundled MIME registrations read from the mime-db catalog beside the app.</summary>
internal static class BundledMimeTypes
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> ByExtension = new(Read);

    internal static string? Resolve(string? extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized is not null && ByExtension.Value.TryGetValue(normalized, out var mimeType)
            ? mimeType
            : null;
    }

    private static IReadOnlyDictionary<string, string> Read()
    {
        var types = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        using (var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "db.json")))
        using (var catalog = JsonDocument.Parse(stream))
        {
            foreach (var entry in catalog.RootElement.EnumerateObject())
            {
                if (NormalizeMimeType(entry.Name) is not { } mimeType)
                    continue;

                if (!types.TryGetValue(mimeType, out var known))
                    types[mimeType] = known = new HashSet<string>(StringComparer.Ordinal);

                if (!entry.Value.TryGetProperty("extensions", out var list))
                    continue;

                foreach (var extension in list.EnumerateArray()
                             .Select(value => NormalizeExtension(value.GetString())).OfType<string>())
                {
                    known.Add(extension);
                }
            }
        }

        var lists = types.ToDictionary(row => row.Key,
            row => row.Value.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var byExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (mimeType, extensions) in lists)
        {
            foreach (var extension in extensions)
            {
                if (byExtension.TryGetValue(extension, out var current) && !MediaMimeType.IsGeneric(current))
                    continue;

                byExtension[extension] = mimeType;
            }
        }

        PreferMediaType(lists, byExtension);
        return byExtension;
    }

    private static void PreferMediaType(Dictionary<string, List<string>> types, Dictionary<string, string> byExtension)
    {
        foreach (var extension in byExtension.Keys.ToArray())
        {
            if (!byExtension[extension].StartsWith("application/", StringComparison.Ordinal))
                continue;

            string? preferred = null;
            var preferredIndex = int.MaxValue;
            foreach (var (mimeType, extensions) in types)
            {
                if (mimeType.StartsWith("application/", StringComparison.Ordinal))
                    continue;

                var index = extensions.FindIndex(candidate => candidate.Equals(extension, StringComparison.Ordinal));
                if (index < 0 || index > preferredIndex ||
                    (index == preferredIndex && string.CompareOrdinal(mimeType, preferred) >= 0))
                {
                    continue;
                }

                preferred = mimeType;
                preferredIndex = index;
            }

            if (preferred is not null)
                byExtension[extension] = preferred;
        }
    }

    private static string? NormalizeMimeType(string? value) =>
        MediaTypeHeaderValue.TryParse(value, out var parsed) && parsed.MediaType is { } mime && !mime.Contains('*')
            ? mime.ToLowerInvariant()
            : null;

    private static string? NormalizeExtension(string? value)
    {
        var suffix = value?.Trim().TrimStart('.');
        return string.IsNullOrEmpty(suffix) || suffix.Any(character => !char.IsAsciiLetterOrDigit(character) &&
            character is not ('.' or '-' or '_' or '+'))
            ? null
            : "." + suffix.ToLowerInvariant();
    }
}

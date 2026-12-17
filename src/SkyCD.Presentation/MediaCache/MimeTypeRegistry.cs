using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Plugins;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Combines the bundled media types with formats advertised by compatible plugins.</summary>
public sealed class MimeTypeRegistry : IMimeTypeRegistry
{
    private static readonly Lazy<IReadOnlyList<MimeTypeRegistration>> Defaults = new(ReadDefaults);
    private static Dictionary<string, string> bundledByExtension = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<MimeTypeRegistration> snapshot = Defaults.Value;
    private IReadOnlyDictionary<string, string[]> overrides = new Dictionary<string, string[]>();

    /// <summary>Resolves one extension from the bundled MIME registration rows.</summary>
    internal static string? ResolveBundledExtension(string? extension)
    {
        _ = Defaults.Value;
        var normalized = NormalizeExtension(extension);
        return normalized is not null && bundledByExtension.TryGetValue(normalized, out var mimeType) ? mimeType : null;
    }

    public IReadOnlyList<MimeTypeRegistration> GetMimeTypes() => GetMimeTypes(Volatile.Read(ref overrides));

    public void SetOverrides(IEnumerable<MimeTypeMappingDocument> values) =>
        Volatile.Write(ref overrides, ReadOverrides(values));

    internal static Dictionary<string, string[]> ReadOverrides(IEnumerable<MimeTypeMappingDocument> values)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (NormalizeMimeType(value.MimeType) is { } mimeType)
                result[mimeType] = value.Extensions.ToArray();
        }

        return result;
    }

    internal IReadOnlyList<MimeTypeRegistration> GetMimeTypes(IReadOnlyDictionary<string, string[]> values)
    {
        var discovered = Volatile.Read(ref snapshot);
        if (values.Count == 0) return discovered;

        var types = discovered.ToDictionary(row => row.MimeType, row => row.Extensions.ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);
        foreach (var (name, extensions) in values)
        {
            if (NormalizeMimeType(name) is not { } normalized) continue;
            if (extensions.Length == 0) types.Remove(normalized);
            else types[normalized] = extensions.Select(NormalizeExtension).OfType<string>().ToHashSet(StringComparer.Ordinal);
        }

        return Freeze(types);
    }

    public void Refresh(IEnumerable<IPluginCapability> capabilities)
    {
        var types = Defaults.Value.ToDictionary(row => row.MimeType,
            row => row.Extensions.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var capability in capabilities)
        {
            try
            {
                switch (capability)
                {
                    case IFileReader reader:
                        AddDescriptor(types, reader.SupportedFormat.MimeTypes, reader.SupportedFormat.Extensions);
                        break;
                    case IFileWriter writer:
                        AddDescriptor(types, writer.SupportedFormat.MimeTypes, writer.SupportedFormat.Extensions);
                        break;
                }
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "mime-types", exception);
            }
        }

        Volatile.Write(ref snapshot, Freeze(types));
    }

    public string? ResolveExtension(string? extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized is null ? null : GetMimeTypes()
            .FirstOrDefault(row => row.Extensions.Contains(normalized, StringComparer.Ordinal))?.MimeType;
    }

    internal string? ResolveConfiguredExtension(string extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized is null ? null : Volatile.Read(ref overrides)
            .Where(mapping => mapping.Value.Any(suffix => NormalizeExtension(suffix) == normalized))
            .Select(mapping => mapping.Key)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static void AddDescriptor(Dictionary<string, HashSet<string>> types,
        IEnumerable<string> mimeTypes, IEnumerable<string> extensions)
    {
        var names = mimeTypes.Select(NormalizeMimeType).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var suffixes = extensions.Select(NormalizeExtension).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        foreach (var name in names)
        {
            types.TryAdd(name, new HashSet<string>(StringComparer.Ordinal));
        }

        foreach (var suffix in suffixes)
        {
            var knownTypes = names.Where(name => types[name].Contains(suffix)).ToArray();
            foreach (var name in knownTypes.Length > 0 ? knownTypes : names)
            {
                types[name].Add(suffix);
            }
        }
    }

    private static IReadOnlyList<MimeTypeRegistration> ReadDefaults()
    {
        // Least preferred source first, matching jshttp/mime-types.
        string?[] sourcePreference = ["nginx", "apache", null, "iana"];
        // Pinned snapshot from https://github.com/jshttp/mime-db/releases/tag/v1.54.0 (MIT).
        using var stream = typeof(MimeTypeRegistry).Assembly.GetManifestResourceStream(
            "SkyCD.Presentation.MediaCache.mime-db.json")!;
        using var catalog = JsonDocument.Parse(stream);
        var types = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string?>(StringComparer.Ordinal);
        var byExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog.RootElement.EnumerateObject())
        {
            var extensions = entry.Value.TryGetProperty("extensions", out var list)
                ? list.EnumerateArray().Select(value => NormalizeExtension(value.GetString())).OfType<string>()
                    .Distinct(StringComparer.Ordinal).ToList()
                : [];
            types[entry.Name] = extensions;
            sources[entry.Name] = entry.Value.TryGetProperty("source", out var source) ? source.GetString() : null;
            foreach (var extension in extensions)
            {
                if (byExtension.TryGetValue(extension, out var current) &&
                    current != "application/octet-stream" &&
                    PreferCurrent(sourcePreference, sources[current], sources[entry.Name], current))
                {
                    continue;
                }

                byExtension[extension] = entry.Name;
            }
        }

        // Pinned Debian media-types 13.0.0 snapshot. Its public-domain mappings augment mime-db.
        using var debianStream = typeof(MimeTypeRegistry).Assembly.GetManifestResourceStream(
            "SkyCD.Presentation.MediaCache.debian-mime.types")!;
        using var debian = new StreamReader(debianStream);
        while (debian.ReadLine() is { } line)
        {
            var fields = line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || NormalizeMimeType(fields[0]) is not { } mimeType)
            {
                continue;
            }

            if (!types.TryGetValue(mimeType, out var known))
            {
                types[mimeType] = known = [];
            }

            foreach (var extension in fields.Skip(1).Select(NormalizeExtension).OfType<string>())
            {
                if (!known.Contains(extension, StringComparer.Ordinal))
                {
                    known.Add(extension);
                }

                byExtension.TryAdd(extension, mimeType);
            }
        }

        PreferMediaType(types, byExtension);
        bundledByExtension = byExtension;
        return Freeze(types.Where(row => row.Value.Count > 0).Select(row =>
            KeyValuePair.Create(row.Key, row.Value.ToHashSet(StringComparer.Ordinal))));
    }

    private static bool PreferCurrent(string?[] sourcePreference, string? currentSource, string? candidateSource, string currentType)
    {
        var currentRank = Array.IndexOf(sourcePreference, currentSource);
        var candidateRank = Array.IndexOf(sourcePreference, candidateSource);
        if (currentRank < 0)
        {
            currentRank = 2;
        }

        if (candidateRank < 0)
        {
            candidateRank = 2;
        }

        return currentRank > candidateRank ||
            (currentRank == candidateRank && currentType.StartsWith("application/", StringComparison.Ordinal));
    }

    /// <summary>
    /// When an application type and a media type both list an extension, keep the media type.
    /// application/mp4 and video/mp4 both claim .mp4; catalog rules follow video/mp4.
    /// </summary>
    private static void PreferMediaType(Dictionary<string, List<string>> types, Dictionary<string, string> byExtension)
    {
        foreach (var extension in byExtension.Keys.ToArray())
        {
            if (!byExtension[extension].StartsWith("application/", StringComparison.Ordinal))
            {
                continue;
            }

            string? preferred = null;
            var preferredIndex = int.MaxValue;
            foreach (var (mimeType, extensions) in types)
            {
                if (mimeType.StartsWith("application/", StringComparison.Ordinal))
                {
                    continue;
                }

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
            {
                byExtension[extension] = preferred;
            }
        }
    }

    private static IReadOnlyList<MimeTypeRegistration> Freeze(IEnumerable<KeyValuePair<string, HashSet<string>>> types) =>
        Array.AsReadOnly(types.OrderBy(row => row.Key, StringComparer.Ordinal)
            .Select(row => new MimeTypeRegistration(row.Key, Array.AsReadOnly(row.Value.Order(StringComparer.Ordinal).ToArray())))
            .ToArray());

    internal static string? NormalizeMimeType(string? value) =>
        MediaTypeHeaderValue.TryParse(value, out var parsed) && parsed.MediaType is { } mime && !mime.Contains('*')
            ? mime.ToLowerInvariant()
            : null;

    internal static string? NormalizeExtension(string? value)
    {
        var suffix = value?.Trim().TrimStart('.');
        return string.IsNullOrEmpty(suffix) || suffix.Any(character => !char.IsAsciiLetterOrDigit(character) &&
            character is not ('.' or '-' or '_' or '+')) ? null : "." + suffix.ToLowerInvariant();
    }
}

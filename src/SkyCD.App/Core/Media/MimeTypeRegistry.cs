using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Database.MimeTypes;

namespace SkyCD.Core.Media;

/// <summary>Combines the bundled media types with formats advertised by compatible plugins.</summary>
public sealed class MimeTypeRegistry : IMimeTypeCollection
{
    private static readonly Lazy<IReadOnlyDictionary<string, string[]>> Defaults = new(ReadDefaults);
    private static ConcurrentDictionary<string, string> bundledByExtension = new(StringComparer.OrdinalIgnoreCase);
    private readonly object updateLock = new();
    private IReadOnlyDictionary<string, string[]> snapshot = Defaults.Value;
    private IReadOnlyDictionary<string, string[]> effective = Defaults.Value;
    private IReadOnlyDictionary<string, string[]> overrides = new Dictionary<string, string[]>();

    /// <summary>Resolves one extension from the bundled MIME registration rows.</summary>
    internal static string? ResolveBundledExtension(string? extension)
    {
        _ = Defaults.Value;
        var normalized = NormalizeExtension(extension);
        return normalized is not null && bundledByExtension.TryGetValue(normalized, out var mimeType) ? mimeType : null;
    }

    private IReadOnlyDictionary<string, string[]> Current => Volatile.Read(ref effective);

    public event EventHandler<MimeTypeMapping>? Changed;

    public int Count => Current.Count;

    public MimeTypeMapping? FindById(string id) =>
        Current.TryGetValue(id, out var extensions)
            ? new MimeTypeMapping(id.ToLowerInvariant(), Array.AsReadOnly(extensions))
            : null;

    private IEnumerable<MimeTypeMapping> Entries =>
        Current.Select(row => new MimeTypeMapping(row.Key, Array.AsReadOnly(row.Value)));

    private IQueryable<MimeTypeMapping> Query => Entries.AsQueryable();

    public Type ElementType => Query.ElementType;
    public Expression Expression => Query.Expression;
    public IQueryProvider Provider => Query.Provider;

    public IEnumerator<MimeTypeMapping> GetEnumerator() => Entries.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void SetOverrides(IEnumerable<MimeTypeMappingDocument> values)
    {
        var mappings = ReadOverrides(values);
        IReadOnlyDictionary<string, string[]> previous;
        IReadOnlyDictionary<string, string[]> current;
        lock (updateLock)
        {
            previous = effective;
            Volatile.Write(ref overrides, mappings);
            RememberExtensions(mappings);
            current = GetMimeTypes(mappings);
            Volatile.Write(ref effective, current);
        }

        NotifyChanges(previous, current);
    }

    /// <summary>
    /// Returns candidates whose MIME type is not already in the effective table.
    /// Existing types keep their extensions.
    /// </summary>
    public IReadOnlyList<MimeTypeMappingDocument> Missing(IReadOnlyDictionary<string, IReadOnlyCollection<string>> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var known = Current.Keys.ToHashSet(StringComparer.Ordinal);
        var added = new List<MimeTypeMappingDocument>();
        foreach (var (name, extensions) in candidates)
        {
            if (NormalizeMimeType(name) is not { } mimeType || !known.Add(mimeType))
            {
                continue;
            }

            var suffixes = extensions.Select(NormalizeExtension).OfType<string>().Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal).ToArray();
            if (suffixes.Length == 0)
            {
                known.Remove(mimeType);
                continue;
            }

            added.Add(new MimeTypeMappingDocument { MimeType = mimeType, Extensions = suffixes.ToList() });
        }

        return added;
    }

    /// <summary>Reads a mime-db JSON document into extension sets keyed by MIME type.</summary>
    internal static void ReadCatalog(Stream stream, Dictionary<string, HashSet<string>> types)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(types);
        using var catalog = JsonDocument.Parse(stream);
        foreach (var entry in catalog.RootElement.EnumerateObject())
        {
            if (NormalizeMimeType(entry.Name) is not { } mimeType)
            {
                continue;
            }

            if (!types.TryGetValue(mimeType, out var known))
            {
                types[mimeType] = known = new HashSet<string>(StringComparer.Ordinal);
            }

            if (!entry.Value.TryGetProperty("extensions", out var list))
            {
                continue;
            }

            foreach (var extension in list.EnumerateArray().Select(value => NormalizeExtension(value.GetString())).OfType<string>())
            {
                known.Add(extension);
            }
        }
    }

    /// <summary>Adds file-format plugin MIME types that have at least one extension.</summary>
    internal static void AddFormats(Dictionary<string, HashSet<string>> types, IEnumerable<IPluginCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(capabilities);
        foreach (var capability in capabilities)
        {
            try
            {
                switch (capability)
                {
                    case IFileReaderCapability reader:
                        AddDescriptor(types, reader.SupportedFormat.MimeTypes, reader.SupportedFormat.Extensions);
                        break;
                    case IFileWriterCapability writer:
                        AddDescriptor(types, writer.SupportedFormat.MimeTypes, writer.SupportedFormat.Extensions);
                        break;
                }
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "mime-types", exception);
            }
        }
    }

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

    internal IReadOnlyDictionary<string, string[]> GetMimeTypes(IReadOnlyDictionary<string, string[]> values)
    {
        var discovered = Volatile.Read(ref snapshot);
        if (values.Count == 0) return discovered;

        var types = discovered.ToDictionary(row => row.Key, row => row.Value.ToHashSet(StringComparer.Ordinal),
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
        var types = Defaults.Value.ToDictionary(row => row.Key,
            row => row.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        AddFormats(types, capabilities);
        IReadOnlyDictionary<string, string[]> previous;
        IReadOnlyDictionary<string, string[]> current;
        lock (updateLock)
        {
            previous = effective;
            Volatile.Write(ref snapshot, Freeze(types));
            current = GetMimeTypes(overrides);
            Volatile.Write(ref effective, current);
        }

        NotifyChanges(previous, current);
    }

    private void NotifyChanges(IReadOnlyDictionary<string, string[]> previous, IReadOnlyDictionary<string, string[]> current)
    {
        if (Changed is not { } handlers)
        {
            return;
        }

        var changed = current.Where(row => !previous.TryGetValue(row.Key, out var old) ||
                !old.SequenceEqual(row.Value))
            .Concat(previous.Where(row => !current.ContainsKey(row.Key)));
        foreach (var row in changed)
        {
            foreach (EventHandler<MimeTypeMapping> handler in handlers.GetInvocationList())
            {
                try { handler(this, new MimeTypeMapping(row.Key, Array.AsReadOnly(row.Value))); }
                catch (Exception exception)
                {
                    PluginFailure.Publish(handler.Method.DeclaringType ?? handler.GetType(), "mime-types", exception);
                }
            }
        }
    }

    public string? ResolveExtension(string? extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized is null ? null : Current
            .FirstOrDefault(row => row.Value.Contains(normalized, StringComparer.Ordinal)).Key;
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

    private static IReadOnlyDictionary<string, string[]> ReadDefaults()
    {
        // MimeDb.Net 1.54.0 ships mime-db's db.json beside the app. Its lookup opens that file from the
        // process directory, so the table is read from the application base directory instead.
        var types = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        using (var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "db.json")))
        {
            ReadCatalog(stream, types);
        }

        var lists = types.ToDictionary(row => row.Key, row => row.Value.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var byExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (mimeType, extensions) in lists)
        {
            foreach (var extension in extensions)
            {
                if (byExtension.TryGetValue(extension, out var current) && !MediaMimeType.IsGeneric(current))
                {
                    continue;
                }

                byExtension[extension] = mimeType;
            }
        }

        PreferMediaType(lists, byExtension);
        bundledByExtension = new ConcurrentDictionary<string, string>(byExtension, StringComparer.OrdinalIgnoreCase);
        return Freeze(lists.Where(row => row.Value.Count > 0).Select(row =>
            KeyValuePair.Create(row.Key, row.Value.ToHashSet(StringComparer.Ordinal))));
    }

    private static void RememberExtensions(IReadOnlyDictionary<string, string[]> mappings)
    {
        _ = Defaults.Value;
        foreach (var (mimeType, extensions) in mappings)
        {
            if (MediaMimeType.IsGeneric(mimeType))
            {
                continue;
            }

            foreach (var extension in extensions)
            {
                bundledByExtension.TryAdd(extension, mimeType);
            }
        }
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

    private static IReadOnlyDictionary<string, string[]> Freeze(IEnumerable<KeyValuePair<string, HashSet<string>>> types) =>
        types.OrderBy(row => row.Key, StringComparer.Ordinal)
            .ToDictionary(row => row.Key, row => row.Value.Order(StringComparer.Ordinal).ToArray(),
                StringComparer.OrdinalIgnoreCase);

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

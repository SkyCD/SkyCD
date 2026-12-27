using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Isolates one gathering run or provider and applies gathering merge rules to writes.</summary>
internal sealed class PropertiesCollectionSnapshot : IPropertiesCollection, IDisposable
{
    private const int MaxCommentLength = 2000;
    private const int MaxTagLength = 128;
    private const int MaxTagCount = 64;
    private readonly IDictionary<string, object?> destination;
    private readonly PropertiesCollection values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object?> defaults = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> writtenKeys = new(StringComparer.OrdinalIgnoreCase);
    private CancellationToken cancellationToken;
    private bool closed;
    private bool discarded;

    public PropertiesCollectionSnapshot(IDictionary<string, object?> destination, bool includeDestination = true)
    {
        this.destination = destination;
        if (includeDestination)
        {
            foreach (var (key, value) in destination)
                values[key] = value;
        }
    }

    // Existing gatherer signatures predate nullable property values. Gathering writes ignore nulls.
#pragma warning disable CS8619
    public IDictionary<string, object> GathererProperties => this;
#pragma warning restore CS8619

    public void SetContext(CancellationToken token, (string Key, object? Value)[] context)
    {
        lock (values)
        {
            token.ThrowIfCancellationRequested();
            EnsureWritable();
            cancellationToken = token;
            foreach (var (key, value) in context)
                if (value is not null) defaults.TryAdd(key, value);
        }
    }

    public void Discard()
    {
        lock (values)
        {
            discarded = true;
            closed = true;
        }
    }

    public IReadOnlyDictionary<string, object> ReadWrites()
    {
        lock (values)
        {
            var writes = new Dictionary<string, object>(writtenKeys.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var key in writtenKeys)
                if (values[key] is { } value) writes.Add(key, value);

            return writes;
        }
    }

    public void RestoreUncaptured(IReadOnlyDictionary<string, object> captured)
    {
        lock (values)
        {
            foreach (var key in writtenKeys.ToArray())
            {
                if (captured.ContainsKey(key) || !writtenKeys.Remove(key)) continue;
                if (destination.TryGetValue(key, out var previous)) values[key] = previous;
                else values.Remove(key);
            }
        }
    }

    public void Commit()
    {
        lock (values)
        {
            if (discarded) return;
            closed = true;
            if (destination is PropertiesCollectionSnapshot parent)
            {
                lock (parent.values)
                {
                    parent.EnsureWritable();
                    CopyToDestination(parent.values);
                }
            }
            else
            {
                CopyToDestination(destination);
            }
        }
    }

    // A scan captures only provider output. Overlay it onto the freshly merged catalog properties
    // so unrelated fields and annotations edited during extraction are preserved.
    internal void CommitOverlay(Func<string, bool> canWrite, IDictionary<string, object?>? current = null)
    {
        lock (values)
        {
            EnsureWritable();
            var target = current ?? destination;
            foreach (var (key, value) in values)
            {
                if (canWrite(key))
                    target[key] = value;
            }
            closed = true;
        }
    }

    private void CopyToDestination(IDictionary<string, object?> target)
    {
        target.Clear();
        foreach (var (key, value) in values)
            target.Add(key, value);
    }

    public object? this[string key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            lock (values)
            {
                EnsureWritable();
                if (value is null || value is string text && string.IsNullOrWhiteSpace(text)) return;

                values.TryGetValue(key, out var previous);
                var collected = CollectPropertyValue(key, previous, value);
                if (collected is not null)
                {
                    values[key] = collected;
                    writtenKeys.Add(key);
                }
            }
        }
    }

    public ICollection<string> Keys => Entries().Select(pair => pair.Key).ToArray();
    public ICollection<object?> Values => Entries().Select(pair => pair.Value).ToArray();
    public int Count => Entries().Length;
    public bool IsReadOnly => false;

    public void Add(string key, object? value)
    {
        lock (values)
        {
            EnsureWritable();
            if (ContainsKey(key)) throw new ArgumentException("The property key already exists.", nameof(key));
            this[key] = value;
        }
    }

    public void Add(KeyValuePair<string, object?> item) => Add(item.Key, item.Value);

    public bool Remove(string key)
    {
        lock (values)
        {
            EnsureWritable();
            writtenKeys.Remove(key);
            return defaults.Remove(key) | values.Remove(key);
        }
    }

    public bool Remove(KeyValuePair<string, object?> item)
    {
        lock (values)
        {
            EnsureWritable();
            return Contains(item) && Remove(item.Key);
        }
    }

    public void Clear()
    {
        lock (values)
        {
            EnsureWritable();
            defaults.Clear();
            values.Clear();
            writtenKeys.Clear();
        }
    }

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool TryGetValue(string key, out object? value)
    {
        lock (values)
            return values.TryGetValue(key, out value) || defaults.TryGetValue(key, out value);
    }

    public bool Contains(KeyValuePair<string, object?> item) =>
        TryGetValue(item.Key, out var value) && EqualityComparer<object?>.Default.Equals(value, item.Value);

    public void CopyTo(KeyValuePair<string, object?>[] array, int index) => Entries().CopyTo(array, index);
    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
        ((IEnumerable<KeyValuePair<string, object?>>)Entries()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Dispose()
    {
        lock (values)
            closed = true;
    }

    private KeyValuePair<string, object?>[] Entries()
    {
        lock (values)
            return values.Concat(defaults.Where(pair => !values.ContainsKey(pair.Key))).ToArray();
    }

    private void EnsureWritable()
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(closed, this);
    }

    private static object? CollectPropertyValue(string key, object? previous, object? value) => key switch
    {
        KnownPropertyKeys.Comment => LongerText(previous, value, MaxCommentLength),
        KnownPropertyKeys.Description => LongerText(previous, value, int.MaxValue),
        KnownPropertyKeys.Tags => MergeTags(previous, value),
        KnownPropertyKeys.Rating => ReadRating(previous) ?? ReadRating(value),
        KnownPropertyKeys.MimeType => value is string mimeType && !string.IsNullOrWhiteSpace(mimeType)
            ? mimeType
            : previous,
        _ => CollectValue(previous, value)
    };

    private static object? CollectValue(object? previous, object? value) => value switch
    {
        null => previous,
        string text when string.IsNullOrWhiteSpace(text) => previous,
        _ when IsNumber(previous) && IsNumber(value) => previous,
        _ => value
    };

    private static bool IsNumber(object? value) =>
        value is byte or sbyte or short or ushort or int or uint or long or ulong or nint or nuint
            or Half or float or double or decimal or Int128 or UInt128;

    private static long? ReadRating(object? value) => value switch
    {
        int stars when stars is >= 1 and <= 5 => stars,
        long stars when stars is >= 1 and <= 5 => stars,
        _ => null
    };

    private static string Clean(string? text) => text?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim() ?? "";

    private static object? LongerText(object? previous, object? value, int maxLength)
    {
        var candidate = Clean(value as string);
        if (candidate.Length > maxLength)
        {
            var length = char.IsHighSurrogate(candidate[maxLength - 1]) ? maxLength - 1 : maxLength;
            candidate = candidate[..length].TrimEnd();
        }

        return candidate.Length > Clean(previous as string).Length ? candidate : previous;
    }

    private static object? MergeTags(object? previous, object? value)
    {
        var incoming = Clean(value as string);
        if (incoming.Length == 0)
        {
            return previous;
        }

        var tags = string.Join("; ", (Clean(previous as string) + ";" + incoming)
            .Split([';', ',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => tag.Length <= MaxTagLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTagCount));
        return tags.Length > 0 ? tags : previous;
    }
}

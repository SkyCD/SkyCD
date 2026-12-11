using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Applies collection rules to a provider's writes and tracks which fields it published.</summary>
internal sealed class GatheringProperties(
    IDictionary<string, object> values,
    ISet<string> published,
    Dictionary<string, object> defaults,
    CancellationToken cancellationToken)
    : IDictionary<string, object>, IDisposable
{
    private readonly PropertiesCollection candidates = new(collecting: true);
    private bool closed;

    public object this[string key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            lock (values)
            {
                EnsureWritable();
                if (value is null || value is string text && string.IsNullOrWhiteSpace(text)) return;

                if (values.TryGetValue(key, out var previous) && !candidates.ContainsKey(key))
                    candidates[key] = previous;

                candidates[key] = value;
                if (candidates.TryGetValue(key, out var collected) && collected is not null)
                {
                    values[key] = collected;
                    published.Add(key);
                }
            }
        }
    }

    public ICollection<string> Keys => Entries().Select(pair => pair.Key).ToArray();
    public ICollection<object> Values => Entries().Select(pair => pair.Value).ToArray();
    public int Count => Entries().Length;
    public bool IsReadOnly => values.IsReadOnly;

    public void Add(string key, object value)
    {
        lock (values)
        {
            EnsureWritable();
            if (ContainsKey(key)) throw new ArgumentException("The property key already exists.", nameof(key));
            this[key] = value;
        }
    }

    public void Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);

    public bool Remove(string key)
    {
        lock (values)
        {
            EnsureWritable();
            candidates.Remove(key);
            published.Remove(key);
            return defaults.Remove(key) | values.Remove(key);
        }
    }

    public bool Remove(KeyValuePair<string, object> item)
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
            candidates.Clear();
            published.Clear();
        }
    }

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool TryGetValue(string key, out object value)
    {
        lock (values)
            return values.TryGetValue(key, out value!) || defaults.TryGetValue(key, out value!);
    }

    public bool Contains(KeyValuePair<string, object> item) =>
        TryGetValue(item.Key, out var value) && EqualityComparer<object>.Default.Equals(value, item.Value);

    public void CopyTo(KeyValuePair<string, object>[] array, int index) => Entries().CopyTo(array, index);
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() =>
        ((IEnumerable<KeyValuePair<string, object>>)Entries()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Dispose()
    {
        lock (values)
            closed = true;
    }

    private KeyValuePair<string, object>[] Entries()
    {
        lock (values)
            return values.Concat(defaults.Where(pair => !values.ContainsKey(pair.Key))).ToArray();
    }

    private void EnsureWritable()
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(closed, this);
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Tracks values explicitly published by a gatherer, even when they match an input value.</summary>
internal sealed class GatheringProperties(IDictionary<string, object> values, ISet<string> published)
    : IDictionary<string, object>
{
    private readonly PropertiesCollection candidates = new(collecting: true);

    public object this[string key]
    {
        get => values[key];
        set
        {
            if (value is null || value is string text && string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var hadValue = values.TryGetValue(key, out var previous);
            if (hadValue && !candidates.ContainsKey(key))
            {
                candidates[key] = previous;
            }

            candidates[key] = value;
            if (candidates.TryGetValue(key, out var collected) && collected is not null)
            {
                values[key] = collected;
                published.Add(key);
            }
        }
    }

    public ICollection<string> Keys => values.Keys;
    public ICollection<object> Values => values.Values;
    public int Count => values.Count;
    public bool IsReadOnly => values.IsReadOnly;

    public void Add(string key, object value)
    {
        if (values.ContainsKey(key))
        {
            values.Add(key, value);
            return;
        }

        this[key] = value;
    }

    public void Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);

    public bool Remove(string key)
    {
        if (!values.Remove(key)) return false;
        candidates.Remove(key);
        published.Remove(key);
        return true;
    }

    public bool Remove(KeyValuePair<string, object> item) => values.Contains(item) && Remove(item.Key);

    public void Clear()
    {
        values.Clear();
        candidates.Clear();
        published.Clear();
    }

    public bool ContainsKey(string key) => values.ContainsKey(key);
    public bool TryGetValue(string key, out object value) => values.TryGetValue(key, out value!);
    public bool Contains(KeyValuePair<string, object> item) => values.Contains(item);
    public void CopyTo(KeyValuePair<string, object>[] array, int index) => values.CopyTo(array, index);
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

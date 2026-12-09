using System.Collections;
using System.Collections.Generic;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Tracks values explicitly published by a gatherer, even when they match an input value.</summary>
internal sealed class GatheringProperties(IDictionary<string, object> values, ISet<string> published)
    : IDictionary<string, object>
{
    public object this[string key]
    {
        get => values[key];
        set
        {
            values[key] = value;
            published.Add(key);
        }
    }

    public ICollection<string> Keys => values.Keys;
    public ICollection<object> Values => values.Values;
    public int Count => values.Count;
    public bool IsReadOnly => values.IsReadOnly;

    public void Add(string key, object value)
    {
        values.Add(key, value);
        published.Add(key);
    }

    public void Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);

    public bool Remove(string key)
    {
        if (!values.Remove(key)) return false;
        published.Remove(key);
        return true;
    }

    public bool Remove(KeyValuePair<string, object> item) => values.Contains(item) && Remove(item.Key);

    public void Clear()
    {
        values.Clear();
        published.Clear();
    }

    public bool ContainsKey(string key) => values.ContainsKey(key);
    public bool TryGetValue(string key, out object value) => values.TryGetValue(key, out value!);
    public bool Contains(KeyValuePair<string, object> item) => values.Contains(item);
    public void CopyTo(KeyValuePair<string, object>[] array, int index) => values.CopyTo(array, index);
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

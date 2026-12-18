using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents;

namespace SkyCD.Documents.Collections;

public class PropertiesCollection : SortedDictionary<string, object?>, ICouchbaseDictionaryFactory, IDictionary<string, object?>
{
    private Dictionary<string, object?>? storedBaselines;
    private HashSet<string>? malformedKeys;

    public PropertiesCollection()
        : base(StringComparer.CurrentCultureIgnoreCase)
    {
    }

    public PropertiesCollection(IDictionary<string, object?> source)
        : base(source, CreateStoredComparer(source?.Keys ?? throw new ArgumentNullException(nameof(source))))
    {
        if (source is PropertiesCollection typed)
        {
            storedBaselines = typed.storedBaselines is null
                ? null
                : new Dictionary<string, object?>(typed.storedBaselines, StringComparer.Ordinal);
            malformedKeys = typed.malformedKeys is null
                ? null
                : new HashSet<string>(typed.malformedKeys, StringComparer.Ordinal);
        }
    }

    private PropertiesCollection(IComparer<string> comparer)
        : base(comparer)
    {
    }

    public new object? this[string key]
    {
        get => base[key];
        set
        {
            RemoveMalformed(key);
            if (value is null || !CatalogPropertyModelRegistry.IsRegisteredModelValue(value))
            {
                RemoveBaseline(key);
            }

            base[key] = value;
        }
    }

    object? IDictionary<string, object?>.this[string key]
    {
        get => base[key];
        set => this[key] = value;
    }

    public new void Add(string key, object? value)
    {
        RemoveMalformed(key);
        RemoveBaseline(key);
        base.Add(key, value);
    }

    void IDictionary<string, object?>.Add(string key, object? value) => Add(key, value);

    public new bool Remove(string key)
    {
        RemoveMalformed(key);
        RemoveBaseline(key);
        return base.Remove(key);
    }

    bool IDictionary<string, object?>.Remove(string key) => Remove(key);

    public new void Clear()
    {
        storedBaselines?.Clear();
        malformedKeys?.Clear();
        base.Clear();
    }

    public IReadOnlyCollection<string> MalformedTypedPropertyKeys =>
        malformedKeys is null
            ? Array.Empty<string>()
            : malformedKeys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    public bool TryGetOriginalStoredValue(string key, out object? value)
    {
        if (storedBaselines is not null)
        {
            if (storedBaselines.TryGetValue(key, out value))
            {
                return true;
            }

            var matchingKey = FindStoredBaselineKey(key);
            if (matchingKey is not null)
            {
                value = storedBaselines[matchingKey];
                return true;
            }
        }

        value = null;
        return false;
    }

    internal void SetHydratedValue(string key, object? value, bool hasBaseline, object? baseline)
    {
        base[key] = value;
        RemoveMalformed(key);
        if (hasBaseline)
        {
            storedBaselines ??= new Dictionary<string, object?>(StringComparer.Ordinal);
            storedBaselines[key] = baseline;
        }
        else
        {
            RemoveBaseline(key);
        }
    }

    internal void MarkMalformed(string key)
    {
        malformedKeys ??= new HashSet<string>(StringComparer.Ordinal);
        malformedKeys.Add(key);
        RemoveBaseline(key);
    }

    internal void ClearHydrationState(string key)
    {
        RemoveMalformed(key);
        RemoveBaseline(key);
    }

    internal void SetStorageValue(string key, object? value) => base[key] = value;

    private string? FindStoredBaselineKey(string key)
    {
        if (storedBaselines is null)
        {
            return null;
        }

        foreach (var storedKey in storedBaselines.Keys)
        {
            if (Comparer.Compare(storedKey, key) == 0)
            {
                return storedKey;
            }
        }

        return null;
    }

    private void RemoveStoredBaselineKey(string key)
    {
        storedBaselines?.Remove(key);
        var matchingKey = FindStoredBaselineKey(key);
        if (matchingKey is not null)
        {
            storedBaselines?.Remove(matchingKey);
        }
    }

    private void RemoveBaseline(string key) => RemoveStoredBaselineKey(key);

    private void RemoveMalformed(string key)
    {
        if (malformedKeys is null || malformedKeys.Count == 0)
        {
            return;
        }

        malformedKeys.Remove(key);
        foreach (var malformedKey in malformedKeys.Where(candidate => Comparer.Compare(candidate, key) == 0).ToArray())
        {
            malformedKeys.Remove(malformedKey);
        }
    }

    IDictionary<string, object?> ICouchbaseDictionaryFactory.CreateForStoredKeys(IEnumerable<string> keys) =>
        new PropertiesCollection(CreateStoredComparer(keys));

    private static IComparer<string> CreateStoredComparer(IEnumerable<string> keys)
    {
        var cultureComparer = StringComparer.CurrentCultureIgnoreCase;
        var firstNames = new Dictionary<string, string>(cultureComparer);
        var ambiguousGroups = new HashSet<string>(cultureComparer);
        foreach (var key in keys)
        {
            if (!firstNames.TryAdd(key, key) && !StringComparer.Ordinal.Equals(firstNames[key], key))
            {
                ambiguousGroups.Add(key);
            }
        }

        if (ambiguousGroups.Count == 0)
        {
            return cultureComparer;
        }

        // Refine fixed culture equivalence classes by ordinal order only in ambiguous groups.
        // Never change a class after insertion, since that could invalidate the sorted tree.
        return Comparer<string>.Create((left, right) =>
        {
            var order = cultureComparer.Compare(left, right);
            return order == 0 && left is not null && ambiguousGroups.Contains(left)
                ? StringComparer.Ordinal.Compare(left, right)
                : order;
        });
    }
}

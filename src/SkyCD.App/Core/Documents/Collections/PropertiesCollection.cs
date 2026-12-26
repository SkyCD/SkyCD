using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite.Mapping;

namespace SkyCD.Documents.Collections;

public class PropertiesCollection : SortedDictionary<string, object?>, ICouchbaseDictionaryFactory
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

    /// <summary>Replaces values while retaining the stored model baselines of surviving exact keys.</summary>
    public PropertiesCollection WithValues(IDictionary<string, object?> values)
    {
        var result = new PropertiesCollection(values);
        var keys = values.Keys.ToHashSet(StringComparer.Ordinal);
        if (storedBaselines is not null)
        {
            result.storedBaselines = storedBaselines.Where(pair => keys.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }
        if (malformedKeys is not null)
        {
            result.malformedKeys = malformedKeys.Where(keys.Contains).ToHashSet(StringComparer.Ordinal);
        }
        return result;
    }

    private PropertiesCollection(IComparer<string> comparer)
        : base(comparer)
    {
    }

    public IReadOnlyCollection<string> MalformedTypedPropertyKeys =>
        malformedKeys is null
            ? Array.Empty<string>()
            : malformedKeys.Where(ContainsKey).OrderBy(key => key, StringComparer.Ordinal).ToArray();

    public bool TryGetOriginalStoredValue(string key, out object? value)
    {
        if (storedBaselines is not null && ContainsKey(key))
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
        if (hasBaseline)
        {
            storedBaselines ??= new Dictionary<string, object?>(StringComparer.Ordinal);
            storedBaselines[key] = baseline;
        }
    }

    internal void MarkMalformed(string key)
    {
        malformedKeys ??= new HashSet<string>(StringComparer.Ordinal);
        malformedKeys.Add(key);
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

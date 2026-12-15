using System;
using System.Collections.Generic;
using SkyCD.Database.CouchbaseLite.Mapping;

namespace SkyCD.Documents.Collections;

public class PropertiesCollection : SortedDictionary<string, object?>, ICouchbaseDictionaryFactory
{
    public PropertiesCollection()
        : base(StringComparer.CurrentCultureIgnoreCase)
    {
    }

    public PropertiesCollection(IDictionary<string, object?> source)
        : base(source, CreateStoredComparer(source?.Keys ?? throw new ArgumentNullException(nameof(source))))
    {
    }

    private PropertiesCollection(IComparer<string> comparer)
        : base(comparer)
    {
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

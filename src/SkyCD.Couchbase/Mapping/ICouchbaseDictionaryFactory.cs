using System.Collections.Generic;

namespace SkyCD.Couchbase.Mapping;

/// <summary>Lets a collection choose its key comparer before stored values are inserted.</summary>
public interface ICouchbaseDictionaryFactory
{
    IDictionary<string, object?> CreateForStoredKeys(IEnumerable<string> keys);
}

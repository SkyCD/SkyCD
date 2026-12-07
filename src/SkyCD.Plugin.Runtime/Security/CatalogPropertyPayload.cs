using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Plugin.Runtime.Security;

internal static class CatalogPropertyPayload
{
    internal static object Prepare(object payload, EncryptedPropertyService service)
    {
        if (payload is IReadOnlyDictionary<string, object?> fields &&
            fields.TryGetValue("nodes", out var nodes) && nodes is not null)
        {
            var prepared = Prepare(nodes, service);
            if (!ReferenceEquals(prepared, nodes))
            {
                return new Dictionary<string, object?>(fields) { ["nodes"] = prepared };
            }
        }

        if (payload is List<Dictionary<string, object?>> rows)
        {
            List<Dictionary<string, object?>>? prepared = null;
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                if (!row.TryGetValue("properties", out var raw) || raw is not Dictionary<string, object?> properties)
                {
                    continue;
                }

                Dictionary<string, object?>? protectedProperties = null;
                foreach (var (name, value) in properties)
                {
                    var protectedValue = service.Prepare(name, value);
                    if (!ReferenceEquals(protectedValue, value))
                    {
                        protectedProperties ??= new Dictionary<string, object?>(properties, properties.Comparer);
                        protectedProperties[name] = protectedValue;
                    }
                }

                if (protectedProperties is not null)
                {
                    prepared ??= rows.ToList();
                    prepared[index] = new Dictionary<string, object?>(row, row.Comparer)
                    {
                        ["properties"] = protectedProperties
                    };
                }
            }

            return prepared ?? rows;
        }

        return payload;
    }
}

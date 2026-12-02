using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.Repositories;

public sealed class PluginRepository : RepositoryBase<PluginDocument>
{
    public new IReadOnlyList<PluginDocument> GetAll()
    {
        return base.GetAll()
            .Where(static mapped => !string.IsNullOrWhiteSpace(mapped.Id))
            .Select(static mapped =>
            {
                mapped.Constraints ??= new PluginConstraintsDocument();
                return mapped;
            })
            .ToList();
    }

    public void UpsertPluginDocuments(IReadOnlyCollection<PluginDocument> discovered) =>
        UpsertPluginDocuments(this, discovered);

    internal static void UpsertPluginDocuments(
        IRepository<PluginDocument> repository, IReadOnlyCollection<PluginDocument> discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);

        var existingById = repository.GetAll()
            .Where(static descriptor => !string.IsNullOrWhiteSpace(descriptor.Id))
            .ToDictionary(static descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase);

        var discoveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in discovered)
        {
            if (string.IsNullOrWhiteSpace(document.Id))
            {
                continue;
            }

            discoveredIds.Add(document.Id);
            if (existingById.TryGetValue(document.Id, out var existing))
            {
                // Only an unseen placeholder with no saved preference adopts the first-discovery default.
                // Discovery metadata also identifies previously seen records saved by older releases.
                var isUninitialized = !existing.IsEnabled && !existing.IsAvailable &&
                    !existing.IsEnabledExplicitlySet && existing.LastDiscoveredAt == default &&
                    string.IsNullOrWhiteSpace(existing.AssemblyPath);
                if (!isUninitialized)
                {
                    document.IsEnabled = existing.IsEnabled;
                }
                document.IsEnabledExplicitlySet = existing.IsEnabledExplicitlySet;
            }

            repository.Save(document.Id, document);
            existingById[document.Id] = document;
        }

        foreach (var existing in existingById.Values.Where(existing => !discoveredIds.Contains(existing.Id)))
        {
            existing.IsAvailable = false;
            existing.IsHostIncompatible = false;
            repository.Save(existing.Id, existing);
        }
    }
}

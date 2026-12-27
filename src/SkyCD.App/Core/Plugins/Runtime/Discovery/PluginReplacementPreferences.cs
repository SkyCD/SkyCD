using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Carries the saved enabled state of a replaced plugin over to the plugins that replace it, so upgrading
/// from a combined plugin does not silently disable the split providers. A preference the user saved for a
/// replacement plugin always wins, and the migrated state is not marked explicit so later changes stay local.
/// </summary>
internal static class PluginReplacementPreferences
{
    internal static void Migrate(IReadOnlyCollection<DiscoveredPlugin> discovered,
        IRepository<PluginDocument> repository)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        ArgumentNullException.ThrowIfNull(repository);

        var existing = repository.GetAll()
            .Where(static document => !string.IsNullOrWhiteSpace(document.Id))
            .ToDictionary(static document => document.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in discovered.Where(static plugin => plugin.ReplacedPluginIds.Count > 0))
        {
            if (!existing.TryGetValue(plugin.Id, out var replacement) || replacement.IsEnabledExplicitlySet)
            {
                continue;
            }

            var replaced = plugin.ReplacedPluginIds
                .Select(id => existing.GetValueOrDefault(id))
                .FirstOrDefault(document => document is not null && document.LastDiscoveredAt != default);
            if (replaced is null || replaced.IsEnabled == replacement.IsEnabled)
            {
                continue;
            }

            replacement.IsEnabled = replaced.IsEnabled;
            repository.Save(replacement.Id, replacement);
        }
    }
}

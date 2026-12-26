using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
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

    internal static IReadOnlySet<string> SearchIdsByName(IRepository<PluginDocument> repository, string term)
    {
        var collection = repository.Collection;
        return DatabaseGate.Run(collection.Database, () =>
        {
            using var query = QueryBuilder
                .Select(SelectResult.Expression(Meta.ID))
                .From(DataSource.Collection(collection))
                .Where(Function.Contains(Function.Lower(Expression.Property(nameof(PluginDocument.Name))),
                    Expression.Parameter("term")));
            query.Parameters = new Parameters().SetString("term", term.ToLowerInvariant());
            using var rows = query.Execute();
            return rows.Select(row => row.GetString("id")).OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        });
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

using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class IndependentCatalogRegistry(DatabaseManager? databases, Func<IReadOnlySet<string>>? resolveSecretNames)
    : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, (string Owner, IndependentCatalog Catalog)> catalogs = new(StringComparer.Ordinal);
    private bool disposed;
    public event Action<string, ICatalog>? Changed;

    public ICatalog Get(string pluginId, string catalogId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogId);
        if (catalogId.Length > 128 || !char.IsAsciiLetterOrDigit(catalogId[0]) ||
            catalogId.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_') ||
            IsReserved(catalogId, "app", 8) || IsReserved(catalogId, "tmp", 32))
        {
            throw new ArgumentException("The catalog identifier must be a non-reserved alphanumeric symbol.", nameof(catalogId));
        }

        return GetOrCreate(pluginId, catalogId, temporary: false);
    }

    private static bool IsReserved(string id, string prefix, int digits) => id.Length == prefix.Length + digits &&
        id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && id.Skip(prefix.Length).All(Uri.IsHexDigit);

    public ICatalog CreateTemporary(string pluginId) =>
        GetOrCreate(pluginId, "tmp" + Guid.NewGuid().ToString("N"), temporary: true);

    public IReadOnlyList<ICatalog> GetOwned(string pluginId)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return catalogs.Values.Where(entry => entry.Owner == pluginId)
                .Select(entry => entry.Catalog).ToArray();
        }
    }

    private ICatalog GetOrCreate(string pluginId, string catalogId, bool temporary)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (catalogs.TryGetValue(catalogId, out var existing))
            {
                return existing.Owner == pluginId ? existing.Catalog
                    : throw new UnauthorizedAccessException("The catalog is open by another plugin.");
            }

            var manager = databases ?? throw new InvalidOperationException("Independent catalog storage is unavailable.");
            var catalog = new IndependentCatalog(manager, catalogId, pluginId, temporary, resolveSecretNames, Remove);
            catalogs.Add(catalogId, (pluginId, catalog));
            Changed?.Invoke(pluginId, catalog);
            return catalog;
        }
    }

    private void Remove(IndependentCatalog catalog)
    {
        lock (gate)
        {
            if (catalogs.TryGetValue(catalog.Id, out var entry) && ReferenceEquals(entry.Catalog, catalog))
            {
                catalogs.Remove(catalog.Id);
                Changed?.Invoke(entry.Owner, catalog);
            }
        }
    }

    public void Dispose()
    {
        IndependentCatalog[] owned;
        lock (gate)
        {
            disposed = true;
            owned = catalogs.Values.Select(entry => entry.Catalog).ToArray();
            catalogs.Clear();
        }

        foreach (var catalog in owned)
        {
            catalog.Dispose();
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents.Repository;

namespace SkyCD.App;

internal static class CatalogScopeLifecycle
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static async Task<T> LoadAndResetForDifferentCatalogAsync<T>(
        Func<Task<T>> load,
        string? currentPath,
        string targetPath,
        VirtualCollectionDocumentRepository collections)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(collections);

        var result = await load();
        if (!IsSameCatalogPath(currentPath, targetPath))
        {
            // Catalog files do not restore virtual collections. A different file starts without
            // the previous catalog's collections.
            ClearCollections(collections);
        }

        return result;
    }

    private static bool IsSameCatalogPath(string? currentPath, string targetPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath))
        {
            return false;
        }

        try
        {
            return Path.GetFullPath(currentPath).Equals(Path.GetFullPath(targetPath), PathComparison);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static void ClearCollections(VirtualCollectionDocumentRepository collections)
    {
        var collectionIds = collections.GetAll().Select(static collection => collection.Id).ToArray();
        if (collectionIds.Length == 0)
        {
            return;
        }

        DatabaseGate.InBatch(collections.Collection.Database, () =>
        {
            foreach (var id in collectionIds)
            {
                using var document = collections.Collection.GetDocument(id);
                if (document is not null)
                {
                    collections.Collection.Delete(document);
                }
            }
        });
    }
}

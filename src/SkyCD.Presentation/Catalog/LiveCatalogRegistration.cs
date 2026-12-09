using System.Threading;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class LiveCatalogRegistration(string pluginId, string folderId, string sourceType,
    CatalogDocumentRepository repository, int generation, OpenCatalogState catalog) : ICatalogMediaToken
{
    private int revoked;

    public string PluginId { get; } = pluginId;

    public string FolderId { get; } = folderId;

    public string SourceType { get; } = sourceType;

    public CatalogDocumentRepository Repository { get; } = repository;

    public bool IsCurrent => Volatile.Read(ref revoked) == 0 &&
                             generation == catalog.Generation &&
                             ReferenceEquals(Repository, catalog.Repository);

    public void Revoke() => Interlocked.Exchange(ref revoked, 1);
}

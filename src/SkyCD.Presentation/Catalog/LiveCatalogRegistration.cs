using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Models;
using SkyCD.Presentation.ViewModels;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.Catalog;

internal sealed class LiveCatalogRegistration(string pluginId, string folderId, string sourceType, LiveSourceType sourceKind,
    CatalogDocumentRepository repository, int generation, OpenCatalogState catalog,
    IEnumerable<string> secretProperties, string? physicalRoot)
{
    private int revoked;

    public string PluginId { get; } = pluginId;

    public string FolderId { get; } = folderId;

    public string SourceType { get; } = sourceType;

    public LiveSourceType SourceKind { get; } = sourceKind;

    public string? PhysicalRoot { get; } = physicalRoot;

    public CatalogDocumentRepository Repository { get; } = repository;

    public IReadOnlySet<string> SecretProperties { get; } = new HashSet<string>(secretProperties, StringComparer.OrdinalIgnoreCase);

    public bool IsCurrent => Volatile.Read(ref revoked) == 0 &&
                             generation == catalog.Generation &&
                             ReferenceEquals(Repository, catalog.Repository);

    public void Revoke() => Interlocked.Exchange(ref revoked, 1);
}

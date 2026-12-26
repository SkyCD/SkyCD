using SkyCD.Database.CouchbaseLite.Attributes;

namespace SkyCD.Documents;

[CouchbaseDocument("catalog_state")]
public sealed class CatalogWorkingStateDocument
{
    public const string DocumentId = "working-catalog";

    [Id] public string Id { get; set; } = DocumentId;
    public string? LastOpenedCatalogPath { get; set; }
}

using System.Linq;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;

namespace SkyCD.Documents;

[CouchbaseDocument("catalog_properties", repositoryType: typeof(CatalogPropertiesDocumentRepository))]
public sealed class CatalogPropertiesDocument
{
    public const string DocumentId = "catalog";

    [Id] public string Id { get; set; } = DocumentId;

    private readonly bool skipPropertyHydration;
    private PropertiesCollection properties = new();

    public CatalogPropertiesDocument()
    {
    }

    private CatalogPropertiesDocument(bool skipPropertyHydration)
    {
        this.skipPropertyHydration = skipPropertyHydration;
    }

    public PropertiesCollection Properties
    {
        get => properties;
        init
        {
            properties = value;
            if (!skipPropertyHydration)
            {
                HydrateProperties();
            }
        }
    }

    public CatalogPropertiesDocument WithStorageProperties(PropertiesCollection properties) =>
        new(skipPropertyHydration: true) { Id = Id, Properties = properties };

    private void HydrateProperties()
    {
        foreach (var key in properties.Keys.ToArray())
        {
            if (!properties.TryGetValue(key, out var raw))
            {
                continue;
            }

            var result = CatalogPropertyModelRegistry.HydrateCatalog(key, raw);
            switch (result.Outcome)
            {
                case CatalogPropertyModelRegistry.HydrationOutcome.Hydrated:
                    properties.SetHydratedValue(key, result.Value, result.HasBaseline, result.Baseline);
                    break;
                case CatalogPropertyModelRegistry.HydrationOutcome.Malformed:
                    properties.MarkMalformed(key);
                    break;
            }
        }
    }
}

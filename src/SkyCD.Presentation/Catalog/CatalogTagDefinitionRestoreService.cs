using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogTagDefinitionRestoreService
{
    public static void Replace(TagDocumentRepository repository, IReadOnlyList<TagDocument> definitions)
    {
        foreach (var tag in repository.GetAll())
        {
            using var document = repository.Collection.GetDocument(tag.Id);
            if (document is not null)
            {
                repository.Collection.Delete(document);
            }
        }

        foreach (var tag in definitions)
        {
            repository.Save(tag.Id, tag);
        }
    }
}

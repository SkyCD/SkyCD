using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Core.Catalog;

internal static class CatalogTagDefinitionRestoreService
{
    public static void Replace(TagDocumentRepository repository, IReadOnlyList<TagDocument> definitions)
    {
        foreach (var tag in repository.GetAll())
        {
            repository.Delete(tag.Id);
        }

        foreach (var tag in definitions)
        {
            repository.Save(tag.Id, tag);
        }
    }
}

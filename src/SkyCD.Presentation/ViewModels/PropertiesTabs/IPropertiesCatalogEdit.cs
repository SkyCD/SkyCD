using System.Collections.Generic;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

/// <summary>Catalog persistence operations available to built-in tab sessions within the dialog's shared edit.</summary>
internal interface IPropertiesCatalogEdit
{
    void CommitGeneral(bool nameChanged, bool commentsChanged, bool ratingChanged);
    void CommitTags();
    void CommitCustomProperties(IReadOnlyDictionary<string, string?> changes);
    void CommitSourceRefresh();
}

using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Applies the catalog effects a media plugin asked for through its schema roles: a preferred display name
/// for the browser for newly published files. The name is derived from captured cache records,
/// so it keeps working offline and never rewrite the catalogued file name.
/// </summary>
public partial class MainWindowViewModel
{
    private static void ApplyPreferredNames(IReadOnlyList<CatalogDocument> items)
    {
        foreach (var item in items)
        {
            item.SetDisplayName(item.Properties.GetValueOrDefault(KnownPropertyKeys.PreferredName) as string);
        }
    }

}

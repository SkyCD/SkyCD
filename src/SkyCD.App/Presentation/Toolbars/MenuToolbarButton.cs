using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.MenuItems;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars;

internal abstract class MenuToolbarButton(
    string commandId, string categoryKey, string titleKey, byte[] icon, ILocalizationService localizer,
    IBuiltInMenuItem action) : BuiltInToolbarButton(commandId, categoryKey, titleKey, icon, localizer)
{
    public override string? Description => action.Description;
    internal override bool CanExecute => action.CanExecuteInMenu;
    internal override Type ExecutionType => action.GetType();

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => action.ExecuteAsync(catalog, selection, cancellationToken);

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        action.IsEnabledAsync(catalog, selection);
}
